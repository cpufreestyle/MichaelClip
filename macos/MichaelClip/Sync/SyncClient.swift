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
        // Look the token up by identity first: the host/port pair may not
        // match the stored row exactly (a peer that moved, or a row whose
        // address was refreshed after the token was issued).
        let token = KnownPeers.all.first(where: {
            $0.host == host && $0.port == port
        })?.peerToken
        ?? KnownPeers.all.first(where: {
            $0.host == host && $0.peerToken?.isEmpty == false
        })?.peerToken
        if let token, !token.isEmpty {
            request.setValue(token, forHTTPHeaderField: "X-MC-Token")
        }
        // Identifies the device that produced the paste, so the receiver can
        // fan the item out to everyone except that origin.
        request.setValue(originId ?? DeviceIdentity.appInstanceId, forHTTPHeaderField: "X-MC-Origin")

        var payload: [String: Any] = [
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
        if let u = item.pasteAppearItem.url { payload["url"] = u }
        if let h = item.pasteAppearItem.html { payload["html"] = h }
        if let c = item.pasteAppearItem.color { payload["color"] = c }
        if let rels = item.pasteAppearItem.relativePathList, !rels.isEmpty {
            payload["relativePathList"] = rels
        }
        if let bp = item.pasteAppearItem.basePath { payload["basePath"] = bp }
        if let ids = item.pasteAppearItem.identifiers { payload["identifiers"] = ids }
        request.httpBody = try JSONSerialization.data(withJSONObject: payload)

        let (_, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
            throw SyncError.connectionFailed("bad status")
        }
    }

    static func pullFile(relativePath: String, basePath: String, host: String, port: Int) async throws -> (fileName: String, data: Data) {
        guard let url = URL(string: "http://" + host + ":" + String(port) + "/pull/file") else {
            throw SyncError.connectionFailed("bad url")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        if let token = KnownPeers.all.first(where: { $0.host == host && $0.port == port })?.peerToken,
           !token.isEmpty {
            request.setValue(token, forHTTPHeaderField: "X-MC-Token")
        }
        request.setValue(DeviceIdentity.appInstanceId, forHTTPHeaderField: "X-MC-Origin")
        request.httpBody = try JSONSerialization.data(withJSONObject: [
            "relativePath": relativePath,
            "basePath": basePath
        ])
        let (data, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse, http.statusCode == 200,
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let b64 = json["base64"] as? String,
              let fileBytes = Data(base64Encoded: b64)
        else {
            throw SyncError.connectionFailed("pullFile failed")
        }
        let name = (json["fileName"] as? String) ?? (relativePath as NSString).lastPathComponent
        return (name, fileBytes)
    }
}
