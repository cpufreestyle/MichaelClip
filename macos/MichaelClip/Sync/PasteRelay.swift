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

    /// host -> last problem. A host is absent once a push to it succeeds, so a
    /// transient network failure clears itself on the next good copy.
    @Published private(set) var problems: [String: PushProblem] = [:]

    func record(_ problem: PushProblem, host: String) {
        if problems[host] != problem { problems[host] = problem }
    }

    func clear(host: String) {
        if problems[host] != nil { problems.removeValue(forKey: host) }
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
                    SyncHealth.shared.clear(host: peer.host)
                } catch let error as SyncError {
                    if case .notPaired = error {
                        SyncHealth.shared.record(.notPaired, host: peer.host)
                    } else {
                        SyncHealth.shared.record(.unreachable, host: peer.host)
                    }
                    NSLog("MichaelClip: relay push to \(peer.host):\(peer.port) failed: \(error)")
                } catch {
                    SyncHealth.shared.record(.unreachable, host: peer.host)
                    NSLog("MichaelClip: relay push to \(peer.host):\(peer.port) failed: \(error)")
                }
            }
        }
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
