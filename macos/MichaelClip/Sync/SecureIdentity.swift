import Foundation
import CryptoKit

// MARK: - Secure identity, mirrors com.crosspaste.secure.SecureStore
// Holds the two key pairs the pairing handshake needs: an Ed25519 signing
// key and a P-256 key-agreement key. The Kotlin side stores these in
// secure.data behind the macOS keychain.

@MainActor
final class SecureIdentity: ObservableObject {
    static let shared = SecureIdentity()

    @Published var isReady = false

    private let signKeyTag = "com.michaelqiu.clip.sign"
    private let cryptKeyTag = "com.michaelqiu.clip.crypt"

    private(set) var signPrivateKey: Curve25519.Signing.PrivateKey?
    private(set) var cryptPrivateKey: P256.KeyAgreement.PrivateKey?

    init() {
        loadOrCreate()
    }

    var signPublicKeyRAW: Data {
        signPrivateKey?.publicKey.rawRepresentation ?? Data()
    }

    var cryptPublicKeyRAW: Data {
        cryptPrivateKey?.publicKey.rawRepresentation ?? Data()
    }

    // Mirrors TrustRequest.signature: sign the canonical pairing payload.
    func sign(_ data: Data) throws -> Data {
        guard let key = signPrivateKey else {
            throw SyncError.notAdvertising
        }
        return try key.signature(for: data)
    }

    private func loadOrCreate() {
        if let signData = Keychain.read(tag: signKeyTag),
           let sign = try? Curve25519.Signing.PrivateKey(rawRepresentation: signData),
           let cryptData = Keychain.read(tag: cryptKeyTag),
           let crypt = try? P256.KeyAgreement.PrivateKey(rawRepresentation: cryptData) {
            signPrivateKey = sign
            cryptPrivateKey = crypt
            isReady = true
            return
        }

        let sign = Curve25519.Signing.PrivateKey()
        let crypt = P256.KeyAgreement.PrivateKey()
        _ = Keychain.store(tag: signKeyTag, data: sign.rawRepresentation)
        _ = Keychain.store(tag: cryptKeyTag, data: crypt.rawRepresentation)
        signPrivateKey = sign
        cryptPrivateKey = crypt
        isReady = true
    }
}

// MARK: - Keychain helpers, mirrors MacosKeychainHelper

enum Keychain {
    static func read(tag: String) -> Data? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: tag,
            kSecReturnData as String: true,
        ]
        var result: AnyObject?
        guard SecItemCopyMatching(query as CFDictionary, &result) == errSecSuccess else {
            return nil
        }
        return result as? Data
    }

    @discardableResult
    static func store(tag: String, data: Data) -> Bool {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: tag,
            kSecValueData as String: data,
        ]
        SecItemDelete(query as CFDictionary)
        return SecItemAdd(query as CFDictionary, nil) == errSecSuccess
    }
}

