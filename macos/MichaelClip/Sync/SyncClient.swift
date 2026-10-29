import Foundation

// MARK: - Client, mirrors SyncClientApi

struct SyncClient {
    static func fetchSyncInfo(host: String, port: Int) async throws -> SyncInfo {
        guard let url = URL(string: "http://" + host + ":" + String(port) + "/sync/syncInfo") else {
            throw SyncError.connectionFailed("bad url")
        }
        let (data, response) = try await URLSession.shared.data(from: url)
        guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
            throw SyncError.connectionFailed("bad status")
        }
        return try JSONDecoder().decode(SyncInfo.self, from: data)
    }

    static func pushPaste(_ item: PasteData, host: String, port: Int, originId: String? = nil) async throws {
        guard let url = URL(string: "http://" + host + ":" + String(port) + "/sync/paste") else {
            throw SyncError.connectionFailed("bad url")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        // The token this peer handed out when we paired with it; its server
        // rejects pushes that do not carry it.
        if let token = KnownPeers.all.first(where: { $0.host == host && $0.port == port })?.peerToken,
           !token.isEmpty {
            request.setValue(token, forHTTPHeaderField: "X-MC-Token")
        }
        // Identifies the device that produced the paste, so the receiver can
        // fan the item out to everyone except that origin.
        request.setValue(originId ?? DeviceIdentity.appInstanceId, forHTTPHeaderField: "X-MC-Origin")

        let payload: [String: Any] = [
            "id": item.id,
            "appInstanceId": item.appInstanceId,
            "favorite": item.favorite,
            "pasteType": item.pasteType.rawValue,
            "source": item.source,
            "size": item.size,
            "hash": item.hash,
            "createTime": item.createTime,
            "remote": false,
            "text": item.pasteAppearItem.text ?? "",
        ]
        request.httpBody = try JSONSerialization.data(withJSONObject: payload)

        let (_, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
            throw SyncError.connectionFailed("bad status")
        }
    }
}
