import Foundation
import Network

// MARK: - Peer tokens
// Pairing proves the peer could read the 6-digit code; the token issued in
// that exchange is what actually gates the sync routes. Every trusted peer
// stores its token and presents it as X-MC-Token on /sync/paste and
// /pull/paste. Tokens are random per pairing and persist across restarts,
// so a paired phone keeps working until it is explicitly forgotten.

enum PeerTokens {
    private static let key = "mc.peerTokens"

    private static var store: [String: String] {
        get {
            guard let data = UserDefaults.standard.data(forKey: key),
                  let decoded = try? JSONDecoder().decode([String: String].self, from: data)
            else { return [:] }
            return decoded
        }
        set {
            if let data = try? JSONEncoder().encode(newValue) {
                UserDefaults.standard.set(data, forKey: key)
            }
        }
    }

    /// Issues (or re-issues) the token a peer id must present.
    static func issue(for peerId: String) -> String {
        guard !peerId.isEmpty else { return "" }
        let token = UUID().uuidString.replacingOccurrences(of: "-", with: "")
        var current = store
        current[peerId] = token
        store = current
        NSLog("MichaelClip: issued sync token to \(peerId)")
        return token
    }

    /// Revokes access when a device is unpaired on the devices screen.
    static func revoke(for peerId: String) {
        var current = store
        current.removeValue(forKey: peerId)
        store = current
    }

    static func isValid(token: String, for peerId: String) -> Bool {
        guard let expected = store[peerId], !expected.isEmpty else { return false }
        // Constant-time compare; the token is the only secret on the route.
        guard token.count == expected.count else { return false }
        var diff: UInt8 = 0
        for (a, b) in zip(token.utf8, expected.utf8) { diff |= a ^ b }
        return diff == 0
    }
}
