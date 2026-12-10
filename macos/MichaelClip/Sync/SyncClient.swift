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

        var status = try await send(payload: payload, host: host, port: port,
                                    originId: originId)
        if status == 403 {
            // The peer's storage was reset or the app was reinstalled, so the
            // token it issued us is gone and it no longer recognizes it. Ask
            // it for the token again — it hands the same one back when it
            // still trusts us — and retry once.
            if let refreshed = try? await refreshToken(host: host, port: port),
               !refreshed.isEmpty {
                status = try await send(payload: payload, host: host, port: port,
                                        originId: originId, token: refreshed)
            }
        }
        guard status == 200 else {
            // A 403 that survived the token recovery means the peer has no
            // record of this device, which re-pairing fixes and waiting does
            // not. Report it as its own case so the caller can say so.
            throw status == 403 ? SyncError.notPaired
                                : SyncError.connectionFailed("bad status")
        }
    }

    /// POSTs the payload and returns the status code.
    private static func send(payload: [String: Any], host: String, port: Int,
                             originId: String?, token: String? = nil) async throws -> Int {
        guard let url = URL(string: "http://" + host + ":" + String(port) + "/sync/paste") else {
            throw SyncError.connectionFailed("bad url")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        let used = token ?? SyncClient.token(forPeerAt: host, port: port)
        if let used, !used.isEmpty {
            request.setValue(used, forHTTPHeaderField: "X-MC-Token")
        }
        // Identifies the device that produced the paste, so the receiver can
        // fan the item out to everyone except that origin.
        request.setValue(originId ?? DeviceIdentity.appInstanceId, forHTTPHeaderField: "X-MC-Origin")
        request.httpBody = try JSONSerialization.data(withJSONObject: payload)
        let (_, response) = try await URLSession.shared.data(for: request)
        return (response as? HTTPURLResponse)?.statusCode ?? 0
    }

    /// Asks the peer for the token it issued us, and stores it.
    ///
    /// The peer answers only when it still trusts this device, so this is
    /// the recovery path for a peer that lost its copy of the token: no
    /// pairing code is needed.
    @discardableResult
    static func refreshToken(host: String, port: Int) async throws -> String {
        guard let url = URL(string: "http://" + host + ":" + String(port) + "/sync/token") else {
            throw SyncError.connectionFailed("bad url")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue(DeviceIdentity.appInstanceId, forHTTPHeaderField: "X-MC-Origin")
        request.setValue(DeviceIdentity.appInstanceId, forHTTPHeaderField: "appInstanceId")
        request.httpBody = try JSONSerialization.data(withJSONObject: [
            "appInstanceId": DeviceIdentity.appInstanceId
        ])
        let (data, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse, http.statusCode == 200,
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let token = json["token"] as? String, !token.isEmpty
        else {
            throw SyncError.connectionFailed("token refresh failed")
        }
        KnownPeers.savePeerToken(host: host, port: port, token: token,
                                 peerAppInstanceId: KnownPeers.appInstanceId(at: host))
        NSLog("MichaelClip: refreshed the token for \(host):\(port)")
        return token
    }

    static func pullFile(relativePath: String, basePath: String, host: String, port: Int) async throws -> (fileName: String, data: Data) {
        guard let url = URL(string: "http://" + host + ":" + String(port) + "/pull/file") else {
            throw SyncError.connectionFailed("bad url")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        if let token = SyncClient.token(forPeerAt: host, port: port), !token.isEmpty {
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

    /// The token a peer issued us when we paired with it. Its server rejects
    /// pushes that do not carry it.
    ///
    /// The token lives on the `KnownPeers` row for that peer: it is what the
    /// peer's `/sync/trust` handed back when we paired, and it is the token
    /// the peer validates our pushes against.
    ///
    /// Looking at the rows by address alone was the bug: the first match
    /// had no token, so the request went out without one and the peer
    /// answered 403. The pushes that happened to work were the ones to a
    /// host with a single row that carried a token, which is why the
    /// symptom looked intermittent.
    static func token(forPeerAt host: String, port: Int) -> String? {
        let peers = KnownPeers.all
        // A row for this address that actually carries a token.
        if let token = peers.first(where: {
            $0.host == host && $0.port == port && $0.peerToken?.isEmpty == false
        })?.peerToken {
            return token
        }
        // Same host, different recorded port: the peer moved or the row was
        // written with an ephemeral port.
        if let token = peers.first(where: {
            $0.host == host && $0.peerToken?.isEmpty == false
        })?.peerToken {
            return token
        }
        return nil
    }
}
