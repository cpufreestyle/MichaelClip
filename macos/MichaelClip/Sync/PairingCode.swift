import Foundation

// MARK: - Pairing code + trust records
// Each device owns a 6-digit code and shows it in its own UI. A peer pairs by
// POSTing /sync/trust with the code it read off the other device, so the
// exchange is mutually confirming. Mirrors com.crosspaste.secure on the
// Kotlin side.

@MainActor
final class PairingCode: ObservableObject {
    static let shared = PairingCode()

    /// The code currently displayed.
    @Published private(set) var current: String = ""

    /// When the current code expires (5 minutes validity)
    private var expiresAt: Date = Date()
    private static let validityInterval: TimeInterval = 300 // 5 minutes

    /// Rate limiting / brute-force protection
    private var failedAttempts: Int = 0
    private var lockedUntil: Date?

    /// deviceId of every peer this device has trusted.
    private var trusted = Set<String>()

    private init() {
        rotate()
    }

    /// Issue a fresh code, invalidating the previous one.
    func rotate() {
        current = Self.generate()
        expiresAt = Date().addingTimeInterval(Self.validityInterval)
        failedAttempts = 0
        lockedUntil = nil
    }

    /// Checks if a submitted token matches the current valid code.
    /// Implements rate limiting and expiration.
    func verify(token: String) -> (valid: Bool, reason: String?) {
        let now = Date()
        if let lock = lockedUntil, now < lock {
            let remain = Int(ceil(lock.timeIntervalSince(now)))
            return (false, "Too many failed attempts. Locked for \(remain)s")
        }

        if now > expiresAt {
            rotate()
            return (false, "Pairing code expired")
        }

        if token == current {
            failedAttempts = 0
            return (true, nil)
        } else {
            failedAttempts += 1
            if failedAttempts >= 5 {
                lockedUntil = now.addingTimeInterval(30) // Lock 30 seconds
                rotate() // Invalidate current code
                return (false, "Too many failed attempts. Code rotated and locked for 30s")
            }
            return (false, "Invalid pairing code")
        }
    }

    func isTrusted(_ deviceId: String) -> Bool {
        trusted.contains(deviceId)
    }

    func grant(_ deviceId: String) {
        guard !deviceId.isEmpty else { return }
        trusted.insert(deviceId)
        NSLog("MichaelClip: trusted \(deviceId)")
    }

    private static func generate() -> String {
        var out = ""
        for _ in 0..<6 {
            out.append(Character(Int.random(in: 0...9).description))
        }
        return out
    }
}