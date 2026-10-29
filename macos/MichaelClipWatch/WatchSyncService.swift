import Foundation
import Network

// MARK: - Watch-side sync server
// Lightweight variant of the desktop SyncServer: same routes and wire format
// (port 13129), but incoming pastes land in PasteStore instead of the system
// pasteboard, because watchOS has none. mDNS advertising uses an NWListener
// service, since NetService is unavailable on watchOS.

@MainActor
final class WatchSyncService: ObservableObject {
    static let shared = WatchSyncService()

    @Published var isRunning = false
    @Published var port: Int = 0
    @Published var lastError: String?

    private var syncListener: NWListener?
    private let preferredPort: UInt16 = 13129

    private init() {}

    private var triedFallback = false

    func start() {
        // Idempotent: scenePhase calls this on every activation, but a live
        // listener should keep its port and Bonjour record untouched.
        guard !isRunning else { return }
        stop()
        triedFallback = false
        startListener(port: preferredPort)
    }

    /// Binds the sync port and advertises it over Bonjour with one listener,
    /// so the SRV port is always the sync port. When the preferred port is
    /// taken (another instance on the same host), retry once on an ephemeral
    /// port; /sync/syncInfo then reports the actual port to peers.
    private func startListener(port: UInt16) {
        let params = NWParameters.tcp
        params.allowLocalEndpointReuse = true

        do {
            let listener = try NWListener(using: params, on: NWEndpoint.Port(rawValue: port)!)
            listener.newConnectionHandler = { [weak self] connection in
                Task { @MainActor in self?.handle(connection) }
            }
            listener.stateUpdateHandler = { [weak self] state in
                Task { @MainActor in
                    switch state {
                    case .ready:
                        let actual = Int(listener.port?.rawValue ?? 0)
                        self?.port = actual
                        self?.isRunning = true
                        self?.lastError = nil
                        self?.updateTXT(listener: listener, port: actual)
                    case .failed(let error):
                        self?.isRunning = false
                        self?.lastError = error.localizedDescription
                        if port != 0, self?.triedFallback == false {
                            self?.triedFallback = true
                            self?.startListener(port: 0)
                        }
                    default:
                        break
                    }
                }
            }

            var txt = NWTXTRecord()
            if let info = try? SyncInfo.local(port: Int(port)),
               let record = try? SyncTXTRecord.build(from: info) {
                for (key, value) in record {
                    txt[key] = value
                }
            }
            listener.service = NWListener.Service(
                name: DeviceIdentity.deviceName,
                type: "_crosspasteService._tcp",
                txtRecord: txt
            )

            listener.start(queue: .global())
            syncListener = listener
        } catch {
            if port != 0, !triedFallback {
                triedFallback = true
                startListener(port: 0)
            } else {
                lastError = error.localizedDescription
            }
        }
    }

    private func updateTXT(listener: NWListener, port: Int) {
        guard let old = listener.service,
              let info = try? SyncInfo.local(port: port),
              let record = try? SyncTXTRecord.build(from: info) else { return }
        var txt = NWTXTRecord()
        for (key, value) in record {
            txt[key] = value
        }
        listener.service = NWListener.Service(
            name: old.name,
            type: old.type,
            txtRecord: txt
        )
    }

    func stop() {
        syncListener?.cancel()
        syncListener = nil
        isRunning = false; port = 0
    }

    private func handle(_ connection: NWConnection) {
        connection.start(queue: .global())
        receive(on: connection)
    }

    private func receive(on connection: NWConnection) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [weak self] data, _, isComplete, error in
            if let data, !data.isEmpty {
                Task { @MainActor in self?.respond(to: data, on: connection) }
            } else if isComplete || error != nil {
                connection.cancel()
            } else {
                Task { @MainActor in self?.receive(on: connection) }
            }
        }
    }

    private func respond(to requestData: Data, on connection: NWConnection) {
        guard let request = String(data: requestData, encoding: .utf8) else {
            connection.cancel()
            return
        }
        var headers: [String: String] = [:]
        if let headRange = request.range(of: "\r\n\r\n") {
            for line in request[request.startIndex..<headRange.lowerBound].components(separatedBy: "\r\n").dropFirst() {
                if let colon = line.firstIndex(of: ":") {
                    headers[String(line[..<colon]).lowercased()] =
                        String(line[line.index(after: colon)...]).trimmingCharacters(in: .whitespaces)
                }
            }
        }
        let peerToken = headers["x-mc-token"] ?? ""
        let originId = headers["x-mc-origin"] ?? "unknown"
        let lines = request.components(separatedBy: "\r\n")
        guard let requestLine = lines.first else { connection.cancel(); return }
        let parts = requestLine.split(separator: " ")
        guard parts.count >= 2 else { connection.cancel(); return }
        let method = String(parts[0])
        let path = String(parts[1])

        let separator = "\r\n\r\n"
        let body: String
        if let range = request.range(of: separator) {
            body = String(request[range.upperBound...])
        } else {
            body = ""
        }

        let (status, payload) = route(method: method, path: path, body: body,
                                      peerToken: peerToken, originId: originId)

        let responseHeaders = [
            "HTTP/1.1 " + status,
            "Content-Type: application/json",
            "Content-Length: " + String(payload.count),
            "Connection: close",
            "",
            "",
        ].joined(separator: "\r\n")
        var response = Data(responseHeaders.utf8)
        response.append(payload)
        connection.send(content: response, completion: .contentProcessed { _ in
            connection.cancel()
        })
    }

    private func route(method: String, path: String, body: String,
                       peerToken: String = "", originId: String = "unknown") -> (String, Data) {
        // Same gate as the desktop server: sync routes need a pairing token.
        if path == "/sync/paste" || path == "/pull/paste" {
            guard PeerTokens.isValid(token: peerToken, for: originId) else {
                return ("403 Forbidden", Data("{\"error\":\"not paired\"}".utf8))
            }
        }
        switch (method, path) {
        case ("GET", "/sync/syncInfo"):
            let info = SyncInfo.local(port: port)
            return ok(try? JSONEncoder().encode(info))
        case ("GET", "/sync/telnet"), ("GET", "/sync/heartbeat"):
            return ok(Data("\"ok\"".utf8))
        case ("POST", "/sync/heartbeat/syncInfo"):
            return ok(Data("\"ok\"".utf8))
        case ("GET", "/sync/showPairingCode"):
            return ok(Data("\"\(PairingCode.shared.current)\"".utf8))
        case ("GET", "/sync/showToken"):
            return ("200 OK", Data())
        case ("POST", "/sync/trust"):
            return handleTrust(body: body)
        case ("POST", "/sync/paste"):
            if let data = body.data(using: .utf8),
               let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                WatchPasteInbox.shared.accept(json, originId: originId)
            }
            return ok(Data("\"ok\"".utf8))
        case ("POST", "/pull/paste"):
            return ok(WatchPasteInbox.shared.pullListJSON())
        default:
            return ("404 Not Found", Data("{\"error\":\"not found\"}".utf8))
        }
    }

    /// POST /sync/trust: validate the code shown on this watch, record the peer.
    private func handleTrust(body: String) -> (String, Data) {
        guard
            let data = body.data(using: .utf8),
            let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
            let pairing = json["pairingRequest"] as? [String: Any]
        else {
            return ("400 Bad Request", Data("{\"error\":\"malformed trust request\"}".utf8))
        }
        let submitted = String(describing: pairing["token"] ?? -1)
        let result = PairingCode.shared.verify(token: submitted)
        guard result.valid else {
            let msg = result.reason ?? "invalid pairing code"
            return ("403 Forbidden", Data("{\"error\":\"\(msg)\"}".utf8))
        }
        var peerId = json["appInstanceId"] as? String ?? ""
        if peerId.isEmpty {
            peerId = pairing["signPublicKey"] as? String ?? ""
        }
        PairingCode.shared.grant(peerId)
        let token = PeerTokens.issue(for: peerId)
        return ok(try? JSONEncoder().encode(["token": token]))
    }

    private func ok(_ payload: Data?) -> (String, Data) {
        ("200 OK", payload ?? Data("null".utf8))
    }
}

// MARK: - Incoming pastes on the watch

@MainActor
final class WatchPasteInbox: ObservableObject {
    static let shared = WatchPasteInbox()

    @Published var received: [PasteData] = []

    func accept(_ json: [String: Any], originId: String = "") {
        guard let hash = json["hash"] as? String else { return }
        let type = PasteType(rawValue: (json["pasteType"] as? Int) ?? -1) ?? .invalid

        let text = json["text"] as? String ?? (json["pasteData"] as? [String: Any])?["text"] as? String
        let url = json["url"] as? String ?? (json["pasteData"] as? [String: Any])?["url"] as? String
        let html = json["html"] as? String ?? (json["pasteData"] as? [String: Any])?["html"] as? String
        let color = json["color"] as? String ?? (json["pasteData"] as? [String: Any])?["color"] as? String

        let item = PasteItem(
            hash: hash,
            size: (json["size"] as? Int64) ?? 0,
            extraInfo: [:],
            text: text,
            url: url,
            html: html,
            color: color
        )
        let data = PasteData(
            id: (json["id"] as? Int64) ?? Int64(Date().timeIntervalSince1970 * 1000),
            appInstanceId: (json["appInstanceId"] as? String) ?? "",
            favorite: (json["favorite"] as? Bool) ?? false,
            pasteAppearItem: item,
            pasteType: type,
            source: (json["source"] as? String) ?? "",
            size: (json["size"] as? Int64) ?? 0,
            hash: hash,
            createTime: (json["createTime"] as? Int64) ?? Int64(Date().timeIntervalSince1970 * 1000),
            pasteSearchContent: json["pasteSearchContent"] as? String,
            pasteState: 1,
            remote: true
        )
        received.insert(data, at: 0)
        PasteStore.shared.add(data)
    }

    func pullListJSON() -> Data? {
        let payload = received.map { item -> [String: Any] in
            [
                "id": item.id,
                "appInstanceId": item.appInstanceId,
                "favorite": item.favorite,
                "pasteType": item.pasteType.rawValue,
                "source": item.source,
                "size": item.size,
                "hash": item.hash,
                "createTime": item.createTime,
                "remote": item.remote,
                "text": item.pasteAppearItem.text ?? "",
            ]
        }
        return try? JSONSerialization.data(withJSONObject: payload)
    }
}
