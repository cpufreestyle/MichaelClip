import Foundation

// MARK: - Paste relay
// When a paste arrives from one peer, every other paired peer should get it
// too, or a Mac-to-phone push never reaches the watch. One hop only: the
// origin is excluded and each receiving device relays at most once (its own
// duplicate check on hash drops the rebroadcast it gets back).

@MainActor
final class PasteRelay {
    static let shared = PasteRelay()

    func forward(_ item: PasteData, originId: String) {
        let peers = KnownPeers.all
        guard !peers.isEmpty else { return }
        let origin = originId.isEmpty ? item.appInstanceId : originId
        Task { @MainActor in
            for peer in peers where peer.appInstanceId != origin {
                // A silent failure here is indistinguishable from "nothing
                // happened" on the receiving device, so it is logged with the
                // address and the reason.
                do {
                    try await SyncClient.pushPaste(
                        item,
                        host: peer.host,
                        port: peer.port,
                        originId: origin
                    )
                } catch {
                    NSLog("MichaelClip: relay push to \(peer.host):\(peer.port) failed: \(error)")
                }
            }
        }
    }
}
