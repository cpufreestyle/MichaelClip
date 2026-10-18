import Foundation

// MARK: - Pairing code + trust records
// Each device owns a 6-digit code and shows it in its own UI. A peer pairs by
// POSTing /sync/trust with the code it read off the other device, so the
// exchange is mutually confirming. Mirrors com.crosspaste.secure on the
// Kotlin side.

@MainActor
final class PairingCode {
    static let shared = PairingCode()

    /// The code currently displayed. Stable until rotated, so the UI does not
    /// change under the user while they are reading it out.
    private(set) var current: String

    /// deviceId of every peer this device has trusted.
    private var trusted = Set<String>()

    private init() {
        current = Self.generate()
    }

    /// Issue a fresh code, invalidating the previous one.
    func rotate() {
        current = Self.generate()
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
        // A 6-digit code has 10^6 values, plenty for one that lives minutes.
        var out = ""
        for _ in 0..<6 {
            out.append(Character(Int.random(in: 0...9).description))
        }
        return out
    }
}