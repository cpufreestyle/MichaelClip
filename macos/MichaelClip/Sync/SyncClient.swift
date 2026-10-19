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

    static func pushPaste(_ item: PasteData, host: String, port: Int) async throws {
        guard let url = URL(string: "http://" + host + ":" + String(port) + "/sync/paste") else {
            throw SyncError.connectionFailed("bad url")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")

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
