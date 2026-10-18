import Foundation
import Network

// MARK: - Sync HTTP server, mirrors the ktor routes in SyncApi

@MainActor
final class SyncServer: ObservableObject {
    static let shared = SyncServer()

    @Published var isRunning = false
    @Published var port: Int = 0
    @Published var lastError: String?

    private var listener: NWListener?

    func start(preferredPort: Int) throws {
        stop()

        let parameters = NWParameters.tcp
        parameters.allowLocalEndpointReuse = true

        let port = NWEndpoint.Port(rawValue: UInt16(clamping: preferredPort)) ?? .any
        let listener = try NWListener(using: parameters, on: port)
        listener.newConnectionHandler = { [weak self] connection in
            Task { @MainActor in self?.handle(connection) }
        }
        listener.stateUpdateHandler = { [weak self] state in
            Task { @MainActor in
                switch state {
                case .ready:
                    self?.port = Int(listener.port?.rawValue ?? 0)
                    self?.isRunning = true
                    self?.lastError = nil
                case .failed(let error):
                    self?.isRunning = false
                    self?.lastError = error.localizedDescription
                    // A busy port is the common case (the real CrossPaste app
                    // owns the configured port). Retry once on an ephemeral
                    // port so this instance can still serve and advertise.
                    if preferredPort != 0 {
                        try? self?.start(preferredPort: 0)
                    }
                case .cancelled:
                    self?.isRunning = false
                default:
                    break
                }
            }
        }
        listener.start(queue: .global())
        self.listener = listener
    }

    func stop() {
        listener?.cancel()
        listener = nil
        isRunning = false
        port = 0
    }

    private func handle(_ connection: NWConnection) {
        connection.start(queue: .global())
        receiveRequest(on: connection)
    }

    private func receiveRequest(on connection: NWConnection) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [weak self] data, _, isComplete, error in
            if let data, !data.isEmpty {
                Task { @MainActor in self?.respond(to: data, on: connection) }
            } else if isComplete || error != nil {
                connection.cancel()
            } else {
                Task { @MainActor in self?.receiveRequest(on: connection) }
            }
        }
    }

    private func respond(to requestData: Data, on connection: NWConnection) {
        guard let request = String(data: requestData, encoding: .utf8) else {
            connection.cancel()
            return
        }

        let lines = request.components(separatedBy: "\r\n")
        guard let requestLine = lines.first else {
            connection.cancel()
            return
        }

        let parts = requestLine.split(separator: " ")
        guard parts.count >= 2 else {
            connection.cancel()
            return
        }

        let method = String(parts[0])
        let path = String(parts[1])

        let separator = "\r\n\r\n"
        let body: String
        if let range = request.range(of: separator) {
            body = String(request[range.upperBound...])
        } else {
            body = ""
        }

        let (status, payload) = route(method: method, path: path, body: body)

        let headers = [
            "HTTP/1.1 " + status,
            "Content-Type: application/json",
            "Content-Length: " + String(payload.count),
            "Connection: close",
            "",
            "",
        ].joined(separator: "\r\n")

        var response = Data(headers.utf8)
        response.append(payload)

        connection.send(content: response, completion: .contentProcessed { _ in
            connection.cancel()
        })
    }

    private func route(method: String, path: String, body: String) -> (String, Data) {
        let info = SyncInfo.local(port: port)

        switch (method, path) {
        case ("GET", "/sync/syncInfo"):
            return ok(try? JSONEncoder().encode(info))

        case ("GET", "/sync/telnet"), ("GET", "/sync/heartbeat"):
            return ok(Data("\"ok\"".utf8))

        case ("POST", "/sync/heartbeat/syncInfo"):
            return ok(Data("\"ok\"".utf8))

        // The real app leaves these empty until a local session is authorized;
        // returning fake data here would make peers think pairing succeeded.
        case ("GET", "/sync/showPairingCode"):
            // The code this device displays; a peer pairs by submitting it.
            return ok(Data("\"\(PairingCode.shared.current)\"".utf8))

        case ("GET", "/sync/showToken"):
            // Token exchange is not part of the code-based pairing flow.
            return ("200 OK", Data())

        case ("POST", "/sync/trust"):
            return handleTrust(body: body)

        case ("POST", "/sync/paste"):
            if let data = body.data(using: .utf8),
               let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                PasteInbox.shared.accept(json)
            }
            return ok(Data("\"ok\"".utf8))

        case ("POST", "/pull/paste"):
            return ok(PasteInbox.shared.pullListJSON())

        case ("POST", "/pull/file"):
            return ok(Data())

        default:
            return ("404 Not Found", Data("{\"error\":\"not found\"}".utf8))
        }
    }
    /// POST /sync/trust. Validates the pairing code the peer read off this
    /// device's screen, then records the peer as trusted.
    private func handleTrust(body: String) -> (String, Data) {
        guard
            let data = body.data(using: .utf8),
            let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
            let pairing = json["pairingRequest"] as? [String: Any]
        else {
            return ("400 Bad Request", Data("{\"error\":\"malformed trust request\"}".utf8))
        }

        let submitted = String(describing: pairing["token"] ?? -1)
        guard submitted == PairingCode.shared.current else {
            NSLog("MichaelClip: trust rejected, wrong pairing code")
            return ("403 Forbidden", Data("{\"error\":\"invalid pairing code\"}".utf8))
        }

        var peerId = json["appInstanceId"] as? String ?? ""
        if peerId.isEmpty {
            peerId = pairing["signPublicKey"] as? String ?? ""
        }
        PairingCode.shared.grant(peerId)
        NSLog("MichaelClip: trust granted to \(peerId)")
        return ok(Data("\"ok\"".utf8))
    }

    private func ok(_ payload: Data?) -> (String, Data) {
        ("200 OK", payload ?? Data("null".utf8))
    }
}

// MARK: - Pairing, mirrors PairingProtocolV3Service (rotating 6-digit code)

@MainActor
final class PairingService: ObservableObject {
    static let shared = PairingService()

    @Published var currentCode: String = "------"
    @Published var currentToken: String = ""

    private var timer: Timer?

    func start() {
        rotate()
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.rotate() }
        }
    }

    func stop() {
        timer?.invalidate()
        timer = nil
    }

    private func rotate() {
        let code = String(format: "%06d", Int.random(in: 0...999999))
        currentCode = code
        currentToken = String(UUID().uuidString.replacingOccurrences(of: "-", with: "").prefix(32))
    }

    func currentCodeJSON() -> Data? {
        try? JSONEncoder().encode(["code": currentCode])
    }

    func currentTokenJSON() -> Data? {
        try? JSONEncoder().encode(["token": currentToken])
    }
}

// MARK: - Incoming pastes, mirrors PasteRouting.handleSyncPaste

@MainActor
final class PasteInbox: ObservableObject {
    static let shared = PasteInbox()

    @Published var received: [PasteData] = []

    func accept(_ json: [String: Any]) {
        guard let hash = json["hash"] as? String else { return }
        let type = PasteType(rawValue: (json["pasteType"] as? Int) ?? -1) ?? .invalid

        let item = PasteItem(
            hash: hash,
            size: (json["size"] as? Int64) ?? 0,
            extraInfo: [:],
            text: json["text"] as? String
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

