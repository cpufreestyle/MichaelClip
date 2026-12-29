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
    /// Bumped on every start/stop so callbacks from a cancelled listener can
    /// never mutate the state of the listener that replaced it. Without this,
    /// a fallback start triggered by `.failed` could race the previous
    /// listener's late `.cancelled` and leave `port = 0` while a healthy
    /// listener is actually bound.
    private var generation = 0

    func start(preferredPort: Int) throws {
        stop()
        generation += 1
        let myGeneration = generation

        let parameters = NWParameters.tcp
        parameters.allowLocalEndpointReuse = true

        let port = NWEndpoint.Port(rawValue: UInt16(clamping: preferredPort)) ?? .any
        let listener = try NWListener(using: parameters, on: port)
        listener.newConnectionHandler = { [weak self] connection in
            Task { @MainActor in self?.handle(connection) }
        }
        listener.stateUpdateHandler = { [weak self] state in
            Task { @MainActor in
                guard let self, myGeneration == self.generation else { return }
                switch state {
                case .ready:
                    self.port = Int(listener.port?.rawValue ?? 0)
                    self.isRunning = true
                    self.lastError = nil
                    DiagLog.write("SYNC", "listener ready port=\(self.port)")
                case .failed(let error):
                    self.isRunning = false
                    // Clear the published port too: observers tie mDNS
                    // advertising to (isRunning, port), so keeping a stale
                    // port here would leave a dead advertisement in the air.
                    self.port = 0
                    self.lastError = error.localizedDescription
                    NSLog("MichaelClip: sync listener failed: " + error.localizedDescription)
                    DiagLog.write("SYNC", "listener failed \(error.localizedDescription)")
                    // A busy port is the common case (the real CrossPaste app
                    // owns the configured port). Retry once on an ephemeral
                    // port so this instance can still serve and advertise.
                    // The delay lets the failed listener release the socket;
                    // starting immediately can hit "address already in use"
                    // against our own previous listener.
                    if preferredPort != 0 {
                        Task { @MainActor in
                            try? await Task.sleep(nanoseconds: 300_000_000)
                            guard myGeneration == self.generation else { return }
                            try? self.start(preferredPort: 0)
                        }
                    }
                case .cancelled:
                    // Only a cancel of the *current* listener clears state;
                    // stale cancels are filtered by the generation guard.
                    self.isRunning = false
                    self.port = 0
                default:
                    break
                }
            }
        }
        listener.start(queue: .global())
        self.listener = listener
    }

    func stop() {
        generation += 1
        listener?.cancel()
        listener = nil
        isRunning = false
        port = 0
    }

    /// Restarts the listener on the configured port, falling back to an
    /// ephemeral one. Used by the health watchdog when the listener accepts
    /// connections but never answers them: a state the OS does not report as
    /// `.failed`, so only an application-level check can catch it.
    func restart(preferredPort: Int) {
        stop()
        do {
            try start(preferredPort: preferredPort)
        } catch {
            NSLog("MichaelClip: sync restart failed: " + error.localizedDescription)
            try? start(preferredPort: 0)
        }
    }

    private func handle(_ connection: NWConnection) {
        connection.start(queue: .global())
        receiveRequest(on: connection)
    }

    /// Remote address of the connection being served. NWConnection keeps it
    /// internally, so the request path re-reads it here: a push carries the
    /// peer's app instance id, and matching it to the stored peer requires
    /// knowing which address it came from.
    private func peerAddress(of connection: NWConnection) -> (String, Int)? {
        guard case .hostPort(let host, let port) = connection.endpoint else { return nil }
        return (String(describing: host).replacingOccurrences(of: "::ffff:", with: ""),
                Int(port.rawValue))
    }

    private func receiveRequest(on connection: NWConnection) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [weak self] data, _, isComplete, error in
            if let data, !data.isEmpty {
                Task { @MainActor in
                    let peer = self?.peerAddress(of: connection)
                    self?.respond(to: data, on: connection,
                                  peerHost: peer?.0 ?? "", peerPort: peer?.1 ?? 0)
                }
            } else if isComplete || error != nil {
                connection.cancel()
            } else {
                Task { @MainActor in self?.receiveRequest(on: connection) }
            }
        }
    }

    private func respond(to requestData: Data, on connection: NWConnection,
                         peerHost: String = "", peerPort: Int = 0) {
        guard let request = String(data: requestData, encoding: .utf8) else {
            connection.cancel()
            return
        }
        // Pull the auth headers before the body is split off.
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
        // The pairing client identifies itself in the body; this is the
        // fallback for peers that only set the header.
        let clientAppInstanceId = headers["appinstanceid"] ?? ""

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

        let (status, payload) = route(method: method, path: path, body: body,
                                      peerToken: peerToken, originId: originId,
                                      peerHost: peerHost, peerPort: peerPort,
                                      clientAppInstanceId: clientAppInstanceId)

        let isHTML = method == "GET" && (path == "/" || path == "/web" || path.hasPrefix("/?"))
        let contentType = isHTML ? "text/html; charset=utf-8" : "application/json"

        let responseHeaders = [
            "HTTP/1.1 " + status,
            "Content-Type: " + contentType,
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

    /// Checks the token against the identity the request claims, then falls
    /// back to the peer at the request's source address.
    ///
    /// A relayed paste carries the *original* source in X-MC-Origin so the
    /// next hop can skip it, but the token was issued to the *direct* sender.
    /// Validating only against the header rejected every relayed item with
    /// 403. The source address identifies the direct sender, and its token is
    /// the one that was actually issued.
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
                       peerHost: String = "", peerPort: Int = 0,
                       clientAppInstanceId: String = "") -> (String, Data) {
        let info = SyncInfo.local(port: port)

        // The sync routes carry clipboard content, so they require a token
        // from a completed pairing. Discovery and pairing itself stay open.
        if path == "/sync/paste" || path == "/pull/paste" || path == "/pull/file" {
            guard Self.isAuthorized(peerToken, originId: originId, peerHost: peerHost) else {
                NSLog("MichaelClip: rejecting unauthenticated \(path) from \(originId)")
                return ("403 Forbidden", Data("{\"error\":\"not paired\"}".utf8))
            }
        }

        switch (method, path) {
        case ("GET", "/"), ("GET", "/web"):
            return ("200 OK", Data(Self.webPortalHTML.utf8))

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
            return handleTrust(body: body, clientAppInstanceId: clientAppInstanceId,
                               peerHost: peerHost)

        // A peer that lost the token this device issued it (its storage was
        // reset, or the app was reinstalled) can ask for it again. The
        // request carries the peer's own app instance id, and only a peer
        // this device already trusts is answered. The token is not rotated:
        // the peer that still holds it would be locked out.
        case ("POST", "/sync/token"):
            return handleTokenRequest(body: body, clientAppInstanceId: clientAppInstanceId)

        case ("POST", "/sync/paste"):
            guard let data = body.data(using: .utf8),
                  let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
            else {
                // Answering "ok" to a body that never parsed told the sender its
                // paste was stored while nothing was recorded or relayed. A peer
                // has no way to tell that apart from success, and the copy is
                // simply missing on this side.
                return ("400 Bad Request", Data("{\"error\":\"malformed paste\"}".utf8))
            }
            PasteInbox.shared.accept(json, originId: originId,
                                     originHost: peerHost, originPort: peerPort)
            return ok(Data("\"ok\"".utf8))

        case ("POST", "/pull/paste"):
            return ok(PasteInbox.shared.pullListJSON())

        case ("POST", "/pull/file"):
            return handlePullFile(body: body)

        default:
            return ("404 Not Found", Data("{\"error\":\"not found\"}".utf8))
        }
    }
    /// POST /sync/trust. Validates the pairing code the peer read off this
    /// device's screen, then records the peer as trusted.
    private func handleTrust(body: String, clientAppInstanceId: String = "",
                             peerHost: String = "") -> (String, Data) {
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
            NSLog("MichaelClip: trust rejected, \(msg)")
            return ("403 Forbidden", Data("{\"error\":\"\(msg)\"}".utf8))
        }

        // The body is the documented place, but a peer that only sends the
        // header must still be keyed correctly, or the token it receives is
        // refused on the very next /sync/paste.
        var peerId = json["appInstanceId"] as? String ?? ""
        if peerId.isEmpty {
            peerId = clientAppInstanceId
        }
        if peerId.isEmpty {
            peerId = pairing["signPublicKey"] as? String ?? ""
        }
        PairingCode.shared.grant(peerId)
        NSLog("MichaelClip: trust granted to \(peerId)")
        // Record the peer so this device can push back. When a phone pairs by
        // submitting our code, this is the only row that gets created, and
        // without it PasteRelay has no target: a copy made here never reaches
        // the phone even though the phone can still send to us.
        // Hand the peer a token it must present on every later /sync/paste
        // and /pull/paste call; that is what actually gates the sync data.
        let token = PeerTokens.issueIfNeeded(for: peerId)
        if !peerHost.isEmpty {
            KnownPeers.record(KnownPeers.Peer(deviceId: peerId,
                                              deviceName: peerId, host: peerHost, port: 13129,
                                              appInstanceId: peerId,
                                              // NOT the value issued above. Each
                                              // side mints its own random token
                                              // when a peer pairs with it and
                                              // returns that in the pairing
                                              // response, so what we just minted
                                              // is only ever presented *to us*, by
                                              // them. Writing it into
                                              // `peerToken` — the field the relay
                                              // sends as X-MC-Token when we push
                                              // *out* — equipped every later push
                                              // with a token this peer had never
                                              // issued, and it answered 403. The
                                              // /sync/token recovery then failed
                                              // too, because a peer that paired by
                                              // submitting our code is not in that
                                              // peer's own trust list. A one-way
                                              // pairing therefore left a row that
                                              // looked usable and could never work,
                                              // in silence.
                                              //
                                              // nil is the honest state. The row
                                              // still supplies the relay with a
                                              // target and an identity, and a
                                              // token-less push now falls through
                                              // to the recovery path, which either
                                              // fetches a real token from a peer
                                              // that does trust us or surfaces
                                              // that the pairing is one-way.
                                              peerToken: nil))
        }
        return ok(try? JSONEncoder().encode(["token": token]))
    }

    /// POST /sync/token. Returns the token this device issued to a peer it
    /// already trusts, so a peer that lost it can recover on its own.
    ///
    /// The peer's app instance id identifies it. Answering only for a peer
    /// this device already trusts keeps the route from handing the token to
    /// anyone who asks.
    private func handleTokenRequest(body: String, clientAppInstanceId: String) -> (String, Data) {
        guard
            let data = body.data(using: .utf8),
            let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        else {
            return ("400 Bad Request", Data("{\"error\":\"malformed token request\"}".utf8))
        }
        var peerId = json["appInstanceId"] as? String ?? ""
        if peerId.isEmpty { peerId = clientAppInstanceId }
        // Either record proves the pairing happened: the trust list is written
        // when a code is verified, and the token is minted in the same handler.
        // Requiring the trust list alone locked a peer out of recovery whenever
        // the two lists disagreed, which is exactly when it needs the token
        // back - after a reinstall or a storage reset on its own side.
        guard !peerId.isEmpty,
              PairingCode.shared.isTrusted(peerId) || PeerTokens.hasToken(for: peerId)
        else {
            NSLog("MichaelClip: token request refused for \(peerId)")
            return ("403 Forbidden", Data("{\"error\":\"not paired\"}".utf8))
        }
        let token = PeerTokens.issueIfNeeded(for: peerId)
        return ok(try? JSONEncoder().encode(["token": token]))
    }

    private func ok(_ payload: Data?) -> (String, Data) {
        ("200 OK", payload ?? Data("null".utf8))
    }

    private func handlePullFile(body: String) -> (String, Data) {
        guard
            let data = body.data(using: .utf8),
            let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
            let relativePath = json["relativePath"] as? String,
            !relativePath.isEmpty
        else {
            return ("400 Bad Request", Data("{\"error\":\"missing relativePath\"}".utf8))
        }
        let basePath = (json["basePath"] as? String) ?? ""
        let rootURL = AppPaths.userData.standardizedFileURL
        let targetURL: URL
        if !basePath.isEmpty && !relativePath.hasPrefix(basePath + "/") {
            targetURL = rootURL.appendingPathComponent(basePath).appendingPathComponent(relativePath).standardizedFileURL
        } else {
            targetURL = rootURL.appendingPathComponent(relativePath).standardizedFileURL
        }
        guard targetURL.path.hasPrefix(rootURL.path),
              let fileBytes = try? Data(contentsOf: targetURL)
        else {
            return ("404 Not Found", Data("{\"error\":\"file not found\"}".utf8))
        }
        let resp: [String: String] = [
            "fileName": targetURL.lastPathComponent,
            "base64": fileBytes.base64EncodedString()
        ]
        return ok(try? JSONEncoder().encode(resp))
    }

    private static let webPortalHTML: String = """
    <!DOCTYPE html>
    <html lang="zh-CN">
    <head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no">
    <meta name="apple-mobile-web-app-capable" content="yes">
    <meta name="apple-mobile-web-app-title" content="MichaelClip">
    <title>MichaelClip Web</title>
    <style>
      :root {
        --bg: #f8fafc; --card: #ffffff; --text: #0f172a; --muted: #64748b;
        --border: #e2e8f0; --primary: #3b82f6; --success: #10b981;
      }
      @media (prefers-color-scheme: dark) {
        :root {
          --bg: #0f172a; --card: #1e293b; --text: #f8fafc; --muted: #94a3b8;
          --border: #334155; --primary: #3b82f6; --success: #10b981;
        }
      }
      * { box-sizing: border-box; -webkit-tap-highlight-color: transparent; }
      body {
        margin: 0; padding: 16px; font-family: -apple-system, BlinkMacSystemFont, sans-serif;
        background: var(--bg); color: var(--text); max-width: 720px; margin-inline: auto;
      }
      header { display: flex; justify-content: space-between; align-items: center; margin-bottom: 16px; }
      h1 { font-size: 20px; margin: 0; }
      .badge { font-size: 12px; padding: 4px 10px; border-radius: 999px; background: var(--card); border: 1px solid var(--border); color: var(--muted); }
      .card { background: var(--card); border: 1px solid var(--border); border-radius: 12px; padding: 14px; margin-bottom: 14px; }
      input, textarea {
        width: 100%; padding: 10px 12px; border-radius: 8px; border: 1px solid var(--border);
        background: var(--bg); color: var(--text); font-size: 15px; outline: none;
      }
      textarea { min-height: 76px; resize: vertical; margin-bottom: 10px; }
      .row { display: flex; gap: 8px; align-items: center; }
      button {
        padding: 10px 16px; border-radius: 8px; border: none; font-size: 14px; font-weight: 600;
        background: var(--primary); color: #fff; cursor: pointer;
      }
      button.secondary { background: transparent; border: 1px solid var(--border); color: var(--text); }
      .item {
        padding: 12px; border-bottom: 1px solid var(--border); cursor: pointer;
        display: flex; justify-content: space-between; align-items: flex-start; gap: 10px;
      }
      .item:last-child { border-bottom: none; }
      .item-text { font-size: 14px; line-height: 1.45; word-break: break-all; white-space: pre-wrap; display: -webkit-box; -webkit-line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
      .item-meta { font-size: 11px; color: var(--muted); margin-top: 4px; }
      .copied-tag { font-size: 12px; color: var(--success); font-weight: 600; flex-shrink: 0; }
      #toast { position: fixed; bottom: 20px; left: 50%; transform: translateX(-50%); background: var(--success); color: #fff; padding: 8px 16px; border-radius: 999px; font-size: 13px; display: none; }
    </style>
    </head>
    <body>
      <header>
        <h1>MichaelClip Web</h1>
        <span class="badge" id="statusBadge">未配对</span>
      </header>

      <div class="card" id="pairCard">
        <div style="font-size:14px;margin-bottom:8px;color:var(--muted)">首次使用请输入 Mac 上的 6 位配对码：</div>
        <div class="row">
          <input id="codeInput" type="tel" maxlength="6" placeholder="6 位数字配对码" />
          <button onclick="pairNow()">配对</button>
        </div>
        <div id="pairMsg" style="font-size:12px;color:#ef4444;margin-top:6px;"></div>
      </div>

      <div id="mainArea" style="display:none">
        <div class="card">
          <textarea id="sendBox" placeholder="在此输入或粘贴文字，一键发送到 Mac 剪贴板..."></textarea>
          <div class="row">
            <button onclick="sendToMac()">发送到电脑剪贴板</button>
            <button class="secondary" onclick="loadHistory()">↻ 刷新列表</button>
          </div>
        </div>
        <div class="card" style="padding:4px 14px" id="listBox">
          <div style="padding:16px 0;color:var(--muted);font-size:14px">正在加载剪贴板历史...</div>
        </div>
      </div>
      <div id="toast">已复制 ✓</div>

      <script>
        let webId = localStorage.getItem('mc_web_id');
        if (!webId) {
          webId = 'WEB-' + Math.random().toString(36).substring(2, 10).toUpperCase();
          localStorage.setItem('mc_web_id', webId);
        }
        let token = localStorage.getItem('mc_web_token') || '';

        function showToast(msg) {
          const t = document.getElementById('toast');
          t.textContent = msg;
          t.style.display = 'block';
          setTimeout(() => { t.style.display = 'none'; }, 1500);
        }

        function updateUI(paired) {
          document.getElementById('pairCard').style.display = paired ? 'none' : 'block';
          document.getElementById('mainArea').style.display = paired ? 'block' : 'none';
          const b = document.getElementById('statusBadge');
          b.textContent = paired ? '已连接 Mac' : '未配对';
          b.style.color = paired ? 'var(--success)' : 'var(--muted)';
        }

        async function pairNow() {
          const code = document.getElementById('codeInput').value.trim();
          const msg = document.getElementById('pairMsg');
          msg.textContent = '';
          try {
            const r = await fetch('/sync/trust', {
              method: 'POST',
              headers: {'Content-Type': 'application/json', 'X-MC-Origin': webId},
              body: JSON.stringify({
                appInstanceId: webId,
                pairingRequest: { token: code, signPublicKey: webId, cryptPublicKey: '', timestamp: Date.now() },
                signature: ''
              })
            });
            const d = await r.json();
            if (r.ok && d.token) {
              token = d.token;
              localStorage.setItem('mc_web_token', token);
              updateUI(true);
              loadHistory();
            } else {
              msg.textContent = d.error || '配对失败';
            }
          } catch (e) {
            msg.textContent = '网络请求失败';
          }
        }

        async function sendToMac() {
          const text = document.getElementById('sendBox').value;
          if (!text) return;
          const r = await fetch('/sync/paste', {
            method: 'POST',
            headers: {'Content-Type': 'application/json', 'X-MC-Token': token, 'X-MC-Origin': webId},
            body: JSON.stringify({
              id: Date.now(), appInstanceId: webId, pasteType: 0,
              source: 'iPad/Web', size: text.length, hash: 'w_' + Date.now(),
              createTime: Date.now(), text: text
            })
          });
          if (r.status === 403) { updateUI(false); return; }
          if (r.ok) {
            document.getElementById('sendBox').value = '';
            showToast('已发送到 Mac 剪贴板 ✓');
            loadHistory();
          }
        }

        function copyText(text) {
          if (navigator.clipboard && window.isSecureContext) {
            navigator.clipboard.writeText(text).then(() => showToast('已复制 ✓'));
            return;
          }
          const ta = document.createElement('textarea');
          ta.value = text;
          ta.style.position = 'fixed';
          ta.style.opacity = '0';
          document.body.appendChild(ta);
          ta.focus();
          ta.select();
          try { document.execCommand('copy'); showToast('已复制 ✓'); } catch (e) {}
          document.body.removeChild(ta);
        }

        async function loadHistory() {
          if (!token) { updateUI(false); return; }
          try {
            const r = await fetch('/pull/paste', {
              method: 'POST',
              headers: {'Content-Type': 'application/json', 'X-MC-Token': token, 'X-MC-Origin': webId},
              body: '{}'
            });
            if (r.status === 403) { updateUI(false); return; }
            const list = await r.json();
            updateUI(true);
            const box = document.getElementById('listBox');
            const valid = (list || []).filter(x => x.text && x.text.trim().length > 0);
            if (!valid.length) {
              box.innerHTML = '<div style="padding:16px 0;color:var(--muted);font-size:14px">暂无文本记录</div>';
              return;
            }
            box.innerHTML = '';
            valid.forEach(item => {
              const div = document.createElement('div');
              div.className = 'item';
              const left = document.createElement('div');
              const txt = document.createElement('div');
              txt.className = 'item-text';
              txt.textContent = item.text;
              const meta = document.createElement('div');
              meta.className = 'item-meta';
              meta.textContent = (item.source || 'Mac') + ' · 点击复制';
              left.appendChild(txt);
              left.appendChild(meta);
              div.appendChild(left);
              div.onclick = () => copyText(item.text);
              box.appendChild(div);
            });
          } catch (e) {}
        }

        if (token) { updateUI(true); loadHistory(); }
        setInterval(() => { if (token) loadHistory(); }, 4000);
      </script>
    </body>
    </html>
    """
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

    func accept(_ json: [String: Any], originId: String = "",
               originHost: String = "", originPort: Int = 0) {
        guard let hash = json["hash"] as? String else { return }
        // Learn the sender's identity from the payload: older pairings stored
        // our own id for this peer, and the relay needs the right one to
        // exclude the origin.
        if let peerAppId = json["appInstanceId"] as? String, !peerAppId.isEmpty {
            KnownPeers.adoptPeerAppInstanceId(host: originHost, port: originPort,
                                              appInstanceId: peerAppId)
        }
        let type = PasteType(rawValue: (json["pasteType"] as? Int) ?? -1) ?? .invalid

        let text = json["text"] as? String ?? (json["pasteData"] as? [String: Any])?["text"] as? String
        let url = json["url"] as? String ?? (json["pasteData"] as? [String: Any])?["url"] as? String
        let html = json["html"] as? String ?? (json["pasteData"] as? [String: Any])?["html"] as? String
        let color = json["color"] as? String ?? (json["pasteData"] as? [String: Any])?["color"] as? String
        var rels = json["relativePathList"] as? [String] ?? (json["pasteData"] as? [String: Any])?["relativePathList"] as? [String]
        var basePath = json["basePath"] as? String ?? (json["pasteData"] as? [String: Any])?["basePath"] as? String
        var identifiers = json["identifiers"] as? String ?? (json["pasteData"] as? [String: Any])?["identifiers"] as? String

        // Direct base64 file/image upload from the Web portal (or direct peers)
        if let fileBase64 = json["fileBase64"] as? String,
           let fileBytes = Data(base64Encoded: fileBase64) {
            let rawName = (json["fileName"] as? String) ?? "upload.bin"
            let safeName = (rawName as NSString).lastPathComponent
            let isImg = (type == .image) || safeName.lowercased().hasSuffix(".png") || safeName.lowercased().hasSuffix(".jpg") || safeName.lowercased().hasSuffix(".jpeg")
            let folderName = isImg ? "images" : "files"
            let relPath = "web/\(Int64(Date().timeIntervalSince1970 * 1000))_\(safeName)"
            let destURL = AppPaths.userData.appendingPathComponent(folderName).appendingPathComponent(relPath)
            try? FileManager.default.createDirectory(at: destURL.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? fileBytes.write(to: destURL, options: .atomic)
            rels = [relPath]
            basePath = folderName
            if isImg { identifiers = "image/x-java-image" }
        }

        let item = PasteItem(
            hash: hash,
            size: (json["size"] as? Int64) ?? 0,
            extraInfo: [:],
            text: text,
            url: url,
            html: html,
            color: color,
            relativePathList: rels,
            count: rels?.count,
            identifiers: identifiers,
            basePath: basePath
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
            pasteSearchContent: (json["pasteSearchContent"] as? String) ?? text ?? rels?.first,
            pasteState: 1,
            remote: true
        )
        received.insert(data, at: 0)
        // The pasteboard list is what the user sees, so a push lands there too.
        PasteStore.shared.add(data)
        // If this remote item references a file/image that does not exist locally yet,
        // pull it from the origin peer in the background and save it to disk.
        let pendingFile: (rel: String, base: String, url: URL)? = {
            guard let firstRel = rels?.first, let bp = basePath,
                  let localURL = item.firstFileURL,
                  !FileManager.default.fileExists(atPath: localURL.path)
            else { return nil }
            return (firstRel, bp, localURL)
        }()
        if let pendingFile {
            // Reach the sender on its real service port. The port that came
            // with the push is the client's ephemeral source port, so it
            // cannot be used to connect back; the peer's stored row holds
            // the port discovery reported.
            if let address = KnownPeers.serviceAddress(forAppInstanceId: originId)
                ?? KnownPeers.serviceAddress(forAppInstanceId: data.appInstanceId) {
                let peerPort = address.port > 0 ? address.port : 13129
                Task { @MainActor in
                    if let pulled = try? await SyncClient.pullFile(relativePath: pendingFile.rel, basePath: pendingFile.base, host: address.host, port: peerPort) {
                        try? FileManager.default.createDirectory(at: pendingFile.url.deletingLastPathComponent(), withIntermediateDirectories: true)
                        try? pulled.data.write(to: pendingFile.url, options: .atomic)
                        PasteStore.shared.reload()
                        if ConfigStore.shared.config.enableClipboardRelay {
                            PasteboardService.shared.writeToClipboard(item)
                        }
                    }
                }
            }
        } else if ConfigStore.shared.config.enableClipboardRelay {
            // Writing a file-backed item whose bytes are not on disk yet would
            // clear the pasteboard and write nothing, because the image is
            // read from disk. That case is handled above, after the pull.
            PasteboardService.shared.writeToClipboard(item)
        }
        // Fan out to every other paired device, single hop: the origin is
        // excluded so the item never loops, and `remote` tagging keeps a
        // rebroadcast from being captured again locally.
        PasteRelay.shared.forward(data, originId: originId)
        #if os(iOS)
        // A paste from the Mac or Android has no LAN route to the watch, so
        // the phone hands it over through WatchConnectivity.
        WatchRelay.shared.send(data)
        #endif
    }

    func pullListJSON() -> Data? {
        var combined: [PasteData] = []
        var seen = Set<String>()
        for item in received + PasteStore.shared.items {
            if seen.insert(item.hash).inserted {
                combined.append(item)
            }
            if combined.count >= 50 { break }
        }
        let payload = combined.map { item -> [String: Any] in
            var dict: [String: Any] = [
                "id": item.id,
                "appInstanceId": item.appInstanceId,
                "favorite": item.favorite,
                "pasteType": item.pasteType.rawValue,
                "source": item.source,
                "size": item.size,
                "hash": item.hash,
                "createTime": item.createTime,
                "remote": item.remote,
                "text": item.pasteAppearItem.text ?? item.pasteAppearItem.url ?? item.pasteSearchContent ?? "",
            ]
            if let rels = item.pasteAppearItem.relativePathList, !rels.isEmpty {
                dict["relativePathList"] = rels
            }
            if let bp = item.pasteAppearItem.basePath {
                dict["basePath"] = bp
            }
            return dict
        }
        return try? JSONSerialization.data(withJSONObject: payload)
    }
}
