import Foundation
import Network
import WatchConnectivity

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

    /// Diagnostics go to a file because watchOS console output does not
    /// reach devicectl reliably; the file is pulled with `devicectl
    /// device copy from` when discovery misbehaves.
    private func diag(_ message: String) {
        let url = AppPaths.logs.appendingPathComponent("sync-diag.log")
        let line = "\(Date()) \(message)\n"
        if let data = line.data(using: .utf8) {
            if let handle = try? FileHandle(forWritingTo: url) {
                handle.seekToEndOfFile()
                handle.write(data)
                try? handle.close()
            } else {
                try? data.write(to: url)
            }
        }
    }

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
                        self?.diag("ready port=\(actual) name=\(DeviceIdentity.deviceName)")
                        self?.port = actual
                        self?.isRunning = true
                        self?.lastError = nil
                        self?.updateTXT(listener: listener, port: actual)
                    case .failed(let error):
                        self?.diag("failed port=\(port) error=\(error.localizedDescription)")
                        self?.isRunning = false
                        self?.lastError = error.localizedDescription
                        if port != 0, self?.triedFallback == false {
                            self?.triedFallback = true
                            self?.startListener(port: 0)
                        }
                    case .waiting(let error):
                        self?.diag("waiting port=\(port) error=\(error.localizedDescription)")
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
            diag("start requested port=\(port)")
        } catch {
            diag("bind threw port=\(port) error=\(error.localizedDescription)")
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

        let peerHost: String
        if case .hostPort(let host, _) = connection.endpoint {
            peerHost = String(describing: host).replacingOccurrences(of: "::ffff:", with: "")
        } else {
            peerHost = ""
        }

        let (status, payload) = route(method: method, path: path, body: body,
                                      peerToken: peerToken, originId: originId,
                                      peerHost: peerHost)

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

    /// Same rule as the desktop server: a relayed paste carries the original
    /// source in X-MC-Origin, but the token belongs to the direct sender at
    /// the request's source address.
    private static func isAuthorized(_ token: String, originId: String,
                                     peerHost: String) -> Bool {
        if PeerTokens.isValid(token: token, for: originId) { return true }
        guard !token.isEmpty, !peerHost.isEmpty else { return false }

        for peer in KnownPeers.all where peer.host == peerHost {
            if !peer.appInstanceId.isEmpty,
               PeerTokens.isValid(token: token, for: peer.appInstanceId) {
                return true
            }
            if !peer.deviceId.isEmpty,
               PeerTokens.isValid(token: token, for: peer.deviceId) {
                return true
            }
        }
        return false
    }

    private func route(method: String, path: String, body: String,
                       peerToken: String = "", originId: String = "unknown",
                       peerHost: String = "") -> (String, Data) {
        // Same gate as the desktop server: sync routes need a pairing token.
        if path == "/sync/paste" || path == "/pull/paste" {
            guard Self.isAuthorized(peerToken, originId: originId, peerHost: peerHost) else {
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
final class WatchPasteInbox: NSObject, ObservableObject {
    static let shared = WatchPasteInbox()

    @Published var received: [PasteData] = []

    private var wcSession: WCSession?
    private var wcStarted = false

    nonisolated static func diag(_ message: String) {
        let url = AppPaths.logs.appendingPathComponent("watch-inbox.log")
        let line = "\(Date()) \(message)\n"
        if let data = line.data(using: .utf8) {
            if let handle = try? FileHandle(forWritingTo: url) {
                handle.seekToEndOfFile()
                handle.write(data)
                try? handle.close()
            } else {
                try? data.write(to: url)
            }
        }
    }

    private override init() {
        super.init()
    }

    /// The watch's own LAN listener is unreachable from other devices (the
    /// phone proxies its traffic), so WatchConnectivity is the transport:
    /// the phone pushes pastes in, and anything picked on the watch goes back
    /// to the phone, which fans it out over the normal sync protocol.
    func startWatchConnectivity() {
        Self.diag("startWatchConnectivity: activating")
        guard WCSession.isSupported(), !wcStarted else { return }
        wcStarted = true
        let session = WCSession.default
        session.delegate = self
        session.activate()
        wcSession = session
    }

    /// Sends a paste chosen on the watch to the phone.
    func send(_ item: PasteData) {
        Self.diag("send: sending item id=\(item.id) text=\(item.pasteAppearItem.text ?? "")")
        guard let session = wcSession,
              session.activationState == .activated else { return }
        let payload = PasteInboxCodec.encode(item)
        session.transferUserInfo(payload)
        if session.isReachable {
            session.sendMessage(payload, replyHandler: nil, errorHandler: nil)
        }
    }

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
        let searchContent = (json["pasteSearchContent"] as? String) ?? text ?? url ?? html ?? ""
        let data = PasteData(
            id: (json["id"] as? Int64) ?? Int64(Date().timeIntervalSince1970 * 1000),
            appInstanceId: (json["appInstanceId"] as? String) ?? "",
            favorite: (json["favorite"] as? Bool) ?? false,
            pasteAppearItem: item,
            pasteType: type,
            source: (json["source"] as? String) ?? "iPhone",
            size: (json["size"] as? Int64) ?? 0,
            hash: hash,
            createTime: (json["createTime"] as? Int64) ?? Int64(Date().timeIntervalSince1970 * 1000),
            pasteSearchContent: searchContent,
            pasteState: 1,
            remote: true
        )
        received.insert(data, at: 0)
        PasteStore.shared.add(data)
        Self.diag("accept: stored item id=\(data.id) text=\(text ?? "") total=\(PasteStore.shared.items.count)")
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

// MARK: - WatchConnectivity wire shape, shared with the phone

enum PasteInboxCodec {
    static func encode(_ item: PasteData) -> [String: Any] {
        var payload: [String: Any] = [
            "id": item.id,
            "appInstanceId": item.appInstanceId,
            "favorite": item.favorite,
            "pasteType": item.pasteType.rawValue,
            "source": item.source,
            "size": item.size,
            "hash": item.hash,
            "createTime": item.createTime,
            "remote": true,
            "pasteSearchContent": item.pasteSearchContent ?? item.pasteAppearItem.text ?? item.pasteAppearItem.url ?? "",
        ]
        let appear = item.pasteAppearItem
        if let text = appear.text { payload["text"] = text }
        if let url = appear.url { payload["url"] = url }
        if let html = appear.html { payload["html"] = html }
        if let color = appear.color { payload["color"] = color }
        return payload
    }
}

extension WatchPasteInbox: WCSessionDelegate {
    nonisolated func session(_ session: WCSession,
                             activationDidCompleteWith state: WCSessionActivationState,
                             error: Error?) {
        let errStr = error?.localizedDescription ?? "none"
        WatchPasteInbox.diag("activationDidCompleteWith: state=\(state.rawValue) err=\(errStr) reachable=\(session.isReachable)")
        let context = session.receivedApplicationContext
        if !context.isEmpty {
            WatchPasteInbox.diag("replaying receivedApplicationContext keys: \(context.keys)")
            Task { @MainActor in WatchPasteInbox.shared.accept(context) }
        }
    }

    nonisolated func session(_ session: WCSession,
                             didReceiveMessage message: [String: Any]) {
        WatchPasteInbox.diag("didReceiveMessage keys: \(message.keys)")
        Task { @MainActor in WatchPasteInbox.shared.accept(message) }
    }

    nonisolated func session(_ session: WCSession,
                             didReceiveApplicationContext applicationContext: [String: Any]) {
        WatchPasteInbox.diag("didReceiveApplicationContext keys: \(applicationContext.keys)")
        Task { @MainActor in WatchPasteInbox.shared.accept(applicationContext) }
    }

    nonisolated func session(_ session: WCSession,
                             didReceiveUserInfo userInfo: [String: Any] = [:]) {
        WatchPasteInbox.diag("didReceiveUserInfo keys: \(userInfo.keys)")
        Task { @MainActor in WatchPasteInbox.shared.accept(userInfo) }
    }

    nonisolated func sessionReachabilityDidChange(_ session: WCSession) {
        WatchPasteInbox.diag("sessionReachabilityDidChange: reachable=\(session.isReachable)")
    }
}
