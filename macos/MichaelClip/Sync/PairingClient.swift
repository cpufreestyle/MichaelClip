import Foundation

// MARK: - Pairing client, mirrors com.crosspaste.net.clientapi.SyncClientApi.trust
// Wire structs match com.crosspaste.dto.secure.*

struct PairingRequestPayload: Encodable {
    let signPublicKey: Data
    let cryptPublicKey: Data
    let token: Int
    let timestamp: Int64
}

struct TrustRequestPayload: Encodable {
    let pairingRequest: PairingRequestPayload
    let signature: Data
    /// The peer keys the token it issues by this value, and it reads it from
    /// the body. Sending it only as a header leaves the peer to fall back to
     /// our public key, and the token we just received is then rejected.
    let appInstanceId: String
}

struct KeyExchangePayload: Encodable {
    let signPublicKey: Data
    let cryptPublicKey: Data
    let timestamp: Int64
    let signature: Data
}

struct TrustConfirmPayload: Encodable {
    let timestamp: Int64
    let signature: Data
}

@MainActor
final class PairingClient: ObservableObject {
    static let shared = PairingClient()

    @Published var status: String = "Not paired"
    @Published var lastError: String?

    private let identity = SecureIdentity.shared

    // MARK: /sync/trust, mirrors SyncClientApi.trust

    func trust(host: String, port: Int, token: String, peerAppInstanceId: String = "",
               peerDeviceId: String = "") async throws {
        // Validate the digits as typed: a code may start with zero, and
        // converting to Int first would drop that zero and make a valid
        // 6-digit code look 5 digits long.
        let trimmed = token.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count == 6, trimmed.allSatisfy({ $0.isNumber }),
              let tokenInt = Int(trimmed) else {
            status = "Waiting for code"
            lastError = "Enter the 6-digit code shown by the other device"
            throw SyncError.connectionFailed("invalid token")
        }
        let timestamp = Int64(Date().timeIntervalSince1970 * 1000)

        let pairing = PairingRequestPayload(
            signPublicKey: identity.signPublicKeyRAW,
            cryptPublicKey: identity.cryptPublicKeyRAW,
            token: tokenInt,
            timestamp: timestamp
        )

        // Canonical payload: signPublicKey || cryptPublicKey || token || timestamp
        var canonical = Data()
        canonical.append(pairing.signPublicKey)
        canonical.append(pairing.cryptPublicKey)
        canonical.append(withUnsafeBytes(of: tokenInt.littleEndian) { Data($0) })
        canonical.append(withUnsafeBytes(of: timestamp.littleEndian) { Data($0) })

        let signature = try identity.sign(canonical)
        let payload = TrustRequestPayload(pairingRequest: pairing, signature: signature,
                                         appInstanceId: DeviceIdentity.appInstanceId)

        DiagLog.write("PAIR", "begin \(host):\(port) peer=\(peerAppInstanceId)/\(peerDeviceId)")
        let url = URL(string: "http://" + host + ":" + String(port) + "/sync/trust")!
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        // A silent 60-second URLSession default timeout makes a blocked peer
        // look like the Pair button does nothing. Fail fast so the card can
        // show a real reason.
        request.timeoutInterval = 8
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONEncoder().encode(payload)

        let data: Data
        let response: URLResponse
        do {
            (data, response) = try await URLSession.shared.data(for: request)
        } catch {
            let reason = Self.explain(error)
            status = "Connection failed"
            lastError = reason
            DiagLog.write("PAIR", "FAIL \(host):\(port) -> \(reason)")
            throw SyncError.connectionFailed(reason)
        }
        guard let http = response as? HTTPURLResponse else {
            DiagLog.write("PAIR", "FAIL \(host):\(port) -> no HTTP response")
            throw SyncError.connectionFailed("no response")
        }

        let body = String(data: data, encoding: .utf8) ?? ""
        if http.statusCode == 200 {
            // The peer returns a one-time token we must present on every
            // later /sync/paste and /pull/paste call.
            var peerToken: String?
            if let resp = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                peerToken = resp["token"] as? String
            }
            status = "Trusted"
            lastError = nil
            DiagLog.write("PAIR", "OK \(host):\(port) tokenPrefix=\(peerToken?.prefix(8) ?? "none")")
            // Remember the address so this peer stays reachable when discovery
            // is not (router multicast isolation, sleeping phone, dead mDNSd).
            // The app instance id has to be the peer's, not ours: the relay
            // excludes the origin by comparing it, and recording our own id
            // makes every forwarded paste come straight back to us.
            // Key the row by the peer's device id when discovery supplied it.
            // A row keyed by address cannot be matched again once the peer
            // moves, which leaves every push aimed at a dead IP.
            let rowId = peerDeviceId.isEmpty
                ? (peerAppInstanceId.isEmpty ? host : peerAppInstanceId)
                : peerDeviceId
            KnownPeers.record(KnownPeers.Peer(
                deviceId: rowId,
                deviceName: host,
                host: host,
                port: port,
                appInstanceId: peerAppInstanceId.isEmpty ? host : peerAppInstanceId,
                // The token has to go in with the row. Saving it in a
                // separate step before this call wrote it to the row that
                // matched the address first, and this call then replaced
                // that row with one carrying no token at all — so the
                // pairing succeeded and the very next push was rejected
                // with 403.
                peerToken: (peerToken?.isEmpty == false) ? peerToken : nil
            ))
            // Also store it on any other row for the same host, so a peer
            // that is stored twice keeps a token on both.
            KnownPeers.savePeerToken(host: host, port: port, token: peerToken ?? "",
                                     peerAppInstanceId: peerAppInstanceId)
        } else {
            status = "Rejected"
            lastError = "HTTP " + String(http.statusCode) + " " + body
            DiagLog.write("PAIR", "REJECT \(host):\(port) HTTP \(http.statusCode) \(body.prefix(200))")
            throw SyncError.connectionFailed(lastError ?? "rejected")
        }
    }

    /// Turns raw URLSession errors into a cause a user can act on.
    private static func explain(_ error: Error) -> String {
        guard let e = error as? URLError else { return error.localizedDescription }
        switch e.code {
        case .timedOut:
            return "连接超时（对方防火墙拦截入站或同步服务未运行）"
        case .cannotConnectToHost:
            return "连接被拒绝（对方同步端口没有程序监听）"
        case .networkConnectionLost:
            return "连接中途断开"
        case .cannotFindHost:
            return "无法解析主机名"
        case .notConnectedToInternet:
            return "本机无网络连接"
        default:
            return e.localizedDescription
        }
    }

    // MARK: /sync/trust/v2/exchange, mirrors SyncClientApi.exchangeKeys

    func exchangeKeys(host: String, port: Int) async throws {
        let timestamp = Int64(Date().timeIntervalSince1970 * 1000)
        let payload = KeyExchangePayload(
            signPublicKey: identity.signPublicKeyRAW,
            cryptPublicKey: identity.cryptPublicKeyRAW,
            timestamp: timestamp,
            signature: try identity.sign(identity.signPublicKeyRAW)
        )

        let url = URL(string: "http://" + host + ":" + String(port) + "/sync/trust/v2/exchange")!
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONEncoder().encode(payload)

        let (_, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse else {
            throw SyncError.connectionFailed("no response")
        }
        status = http.statusCode == 200 ? "Keys exchanged" : "Exchange rejected"
    }
}

