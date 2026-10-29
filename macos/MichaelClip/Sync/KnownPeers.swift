import Foundation

// MARK: - Known peers, mirrors com.crosspaste.paste.SyncRuntimeInfoEntity
// Addresses of devices we have already paired with, so they stay reachable
// even when discovery is temporarily unavailable (router multicast isolation,
// a sleeping phone, or a dead mDNS daemon). Discovery remains the primary
// path; this is only a fallback and a place to retry.
enum KnownPeers {
    struct Peer: Codable, Equatable {
        let deviceId: String
        let deviceName: String
        var host: String
        var port: Int
        let appInstanceId: String
        /// Token the peer issued us when we paired with it. Empty for legacy
        /// entries recorded before peer tokens existed; those peers must
        /// re-pair before we can push to them again.
        var peerToken: String?
    }

    private static let key = "mc.knownPeers"

    static var all: [Peer] {
        guard let data = UserDefaults.standard.data(forKey: key),
              let decoded = try? JSONDecoder().decode([Peer].self, from: data)
        else { return [] }
        return decoded
    }

    static func record(_ peer: Peer) {
        var list = all.filter { $0.deviceId != peer.deviceId }
        list.insert(peer, at: 0)
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
    }

    /// Stores (or clears) the token a peer issued us at pairing time.
    static func savePeerToken(host: String, port: Int, token: String) {
        guard let idx = all.firstIndex(where: { $0.host == host && $0.port == port }) else { return }
        var list = all
        list[idx].peerToken = token.isEmpty ? nil : token
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
    }

    /// Updates just the address of an existing entry, keeping the rest intact.
    static func updateAddress(deviceId: String, host: String, port: Int) {
        guard let idx = all.firstIndex(where: { $0.deviceId == deviceId }) else { return }
        var list = all
        list[idx].host = host
        list[idx].port = port
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
    }

    static func forget(deviceId: String) {
        let list = all.filter { $0.deviceId != deviceId }
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
    }
}