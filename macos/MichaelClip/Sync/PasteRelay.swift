import Foundation

// MARK: - Paste relay
// When a paste arrives from one peer, every other paired peer should get it
// too, or a Mac-to-phone push never reaches the watch. One hop only: the
// origin is excluded and each receiving device relays at most once (its own
// duplicate check on hash drops the rebroadcast it gets back).

/// Why the last push to a peer failed. Kept per host so the device card can
/// name the device that needs attention instead of failing silently: a paste
/// that never arrives is otherwise indistinguishable from a paste that was
/// never captured.
enum PushProblem: Equatable {
    /// The peer answered 403 and refused the token recovery, so it holds no
    /// record of this device. The pairing exists in one direction only and
    /// must be repeated from here.
    case notPaired
    /// The peer did not answer at all (asleep, wrong address, firewall).
    case unreachable
}

@MainActor
final class SyncHealth: ObservableObject {
    static let shared = SyncHealth()

    /// Peer identity -> last problem. A peer is absent once a push to it
    /// succeeds, so a transient network failure clears itself on the next good
    /// copy.
    ///
    /// Keyed by identity, not by address: the device card is built from what
    /// discovery reports, and discovery may already know a fresher address than
    /// the row the push used. Keying by host made the warning invisible exactly
    /// when the stored address had gone stale - the common case after a peer
    /// reconnected to another network.
    @Published private(set) var problems: [String: PushProblem] = [:]

    func record(_ problem: PushProblem, identity: String) {
        if problems[identity] != problem { problems[identity] = problem }
    }

    func clear(identity: String) {
        if problems[identity] != nil { problems.removeValue(forKey: identity) }
    }
}

@MainActor
final class PasteRelay {
    static let shared = PasteRelay()

    func forward(_ item: PasteData, originId: String) {
        let peers = KnownPeers.all
        guard !peers.isEmpty else { return }
        let origin = originId.isEmpty ? item.appInstanceId : originId
        let own = DeviceIdentity.appInstanceId
        let local = Self.localAddresses()

        // One delivery per machine, not per row. Pairing can leave several rows
        // for the same address - one recorded by identity and one by address, or
        // a device that re-paired after its address changed - and pushing per
        // row delivered the same copy to that machine once for every row it had.
        // Observed on the Windows box at 172.16.20.249, which carries a tokenless
        // "单位" row and a paired row: one copy arrived six times.
        // The row with a token wins, so collapsing rows never loses credentials.
        var targets: [String: KnownPeers.Peer] = [:]
        var order: [String] = []
        for peer in peers
        where !peer.host.isEmpty
            && peer.appInstanceId != origin
            && peer.appInstanceId != own
            && peer.deviceId != own
            && !local.contains(peer.host) {
            let key = peer.host + ":" + String(peer.port)
            guard let existing = targets[key] else {
                targets[key] = peer
                order.append(key)
                continue
            }
            let existingHasToken = existing.peerToken?.isEmpty == false
            let peerHasToken = peer.peerToken?.isEmpty == false
            if peerHasToken && !existingHasToken { targets[key] = peer }
        }

        Task { @MainActor in
            for key in order {
                guard let peer = targets[key] else { continue }
                // A silent failure here is indistinguishable from "nothing
                // happened" on the receiving device, so it is logged with the
                // address and the reason, and shown on that device's card.
                do {
                    try await SyncClient.pushPaste(
                        item,
                        host: peer.host,
                        port: peer.port,
                        originId: origin
                    )
                    SyncHealth.shared.clear(identity: Self.identity(of: peer))
                } catch let error as SyncError {
                    if case .notPaired = error {
                        SyncHealth.shared.record(.notPaired, identity: Self.identity(of: peer))
                    } else {
                        SyncHealth.shared.record(.unreachable, identity: Self.identity(of: peer))
                    }
                    NSLog("MichaelClip: relay push to \(peer.host):\(peer.port) failed: \(error)")
                } catch {
                    SyncHealth.shared.record(.unreachable, identity: Self.identity(of: peer))
                    NSLog("MichaelClip: relay push to \(peer.host):\(peer.port) failed: \(error)")
                }
            }
        }
    }

    /// The stable key for a peer row: its app instance id when recorded, and
    /// its address only as a last resort for legacy rows.
    static func identity(of peer: KnownPeers.Peer) -> String {
        if !peer.appInstanceId.isEmpty { return peer.appInstanceId }
        if !peer.deviceId.isEmpty { return peer.deviceId }
        return peer.host
    }

    /// Addresses that belong to this machine.
    ///
    /// A `KnownPeers` row can point at one of our own interfaces: a trust
    /// request whose source address happened to be a local interface, or a
    /// self-test, records this device as one of its own peers. Pushing through
    /// such a row makes this machine a remote peer of itself — its own server
    /// accepts the item (the token is valid, it issued it), stores it as a
    /// received paste, and relays it out again. Every genuine peer then gets the
    /// same copy twice, and the list fills with entries that were never copied
    /// anywhere. Those rows are skipped instead: they can only echo.
    private static func localAddresses() -> Set<String> {
        var set = Set(NetworkInfo.localHostInfoList().map(\.hostAddress))
        set.insert("127.0.0.1")
        set.insert("::1")
        return set
    }
}
