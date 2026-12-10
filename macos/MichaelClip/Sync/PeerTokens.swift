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

    /// The token a peer id must present, issued only if it has none yet.
    ///
    /// A repeated pairing must not rotate the token: the peer that asks to
    /// be trusted is handed the token, but the other side — the device that
    /// submitted the pairing code — keeps the token it was given earlier
    /// and never learns about the new one. Rotating here invalidated that
    /// side's token, and its next push was answered with 403 until the
    /// pairing was repeated from the other direction. Keeping the token
    /// stable means both sides hold the same one.
    static func issueIfNeeded(for peerId: String) -> String {
        guard !peerId.isEmpty else { return "" }
        if let existing = store[peerId], !existing.isEmpty { return existing }
        return issue(for: peerId)
    }

    /// Revokes access when a device is unpaired on the devices screen.
    static func revoke(for peerId: String) {
        var current = store
        current.removeValue(forKey: peerId)
        store = current
    }

    /// True when this device has already issued a token to that peer, which
    /// only happens from a pairing whose code was verified. Used as an
    /// alternative proof of pairing by /sync/token: the trust list and the
    /// token table are written by the same handler but stored separately, and
    /// they have been observed to disagree - a phone held a token here while
    /// absent from the trust list, which silently disabled the 403 recovery on
    /// every push it made.
    static func hasToken(for peerId: String) -> Bool {
        guard !peerId.isEmpty else { return false }
        return store[peerId]?.isEmpty == false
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
