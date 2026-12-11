package com.michaelqiu.clip.core;

import android.util.Log;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Enumeration;
import java.util.List;

/**
 * Sync HTTP server, mirrors the ktor routes in com.crosspaste.net.SyncApi.
 */
public final class SyncServer {
    private static final String TAG = "SyncServer";
    /** The port every MichaelClip endpoint starts on; used when a peer's
     *  own port is not yet known, until discovery reports the real one. */
    static final int DEFAULT_PORT = 13129;
    private static SyncServer instance;

    private ServerSocket socket;
    private Thread thread;
    private volatile boolean running;
    private int port;
    private final List<PasteData> inbox = new ArrayList<PasteData>();

    private SyncServer() {}

    public static synchronized SyncServer get() {
        if (instance == null) {
            instance = new SyncServer();
        }
        return instance;
    }

    public synchronized void start(int preferredPort) {
        if (running) return;
        try {
            socket = new ServerSocket(preferredPort, 50, InetAddress.getByName("0.0.0.0"));
        } catch (IOException e) {
            Log.w(TAG, "port busy, falling back to ephemeral", e);
            try {
                socket = new ServerSocket(0, 50, InetAddress.getByName("0.0.0.0"));
            } catch (IOException e2) {
                Log.e(TAG, "cannot bind any port", e2);
                return;
            }
        }
        port = socket.getLocalPort();
        running = true;
        thread = new Thread(new Runnable() {
            @Override
            public void run() { acceptLoop(); }
        }, "sync-server");
        thread.setDaemon(true);
        thread.start();
        Log.i(TAG, "listening on " + port);
    }

    public synchronized void stop() {
        running = false;
        if (socket != null) {
            try { socket.close(); } catch (IOException ignored) {}
            socket = null;
        }
    }

    public int port() { return port; }

    private void acceptLoop() {
        while (running) {
            try {
                Socket s = socket.accept();
                handle(s);
            } catch (IOException e) {
                if (running) Log.w(TAG, "accept failed", e);
            }
        }
    }

    private void handle(Socket s) {
        // Capture the sender's address before parsing: a push carries the
        // peer's app instance id, and matching it to the stored peer requires
        // knowing which address it came from.
        String peerHost = "";
        try {
            if (s.getRemoteSocketAddress() instanceof java.net.InetSocketAddress) {
                peerHost = ((java.net.InetSocketAddress) s.getRemoteSocketAddress())
                        .getHostString();
            }
        } catch (Exception ignored) {}
        final String originHost = peerHost;
        try {
            s.setSoTimeout(5000);
            // Parse the head from a byte buffer, then read exactly
            // Content-Length bytes. A BufferedReader buffers ahead and
            // consumes part of the body, which silently corrupts JSON.
            java.io.InputStream raw = s.getInputStream();

            ByteArrayOutputStream head = new ByteArrayOutputStream();
            int prev = -1;
            while (true) {
                int b = raw.read();
                if (b < 0) return;
                head.write(b);
                // Stop at the blank line that ends the header block.
                if (prev == 13 && b == 10 && head.toString("UTF-8").endsWith(CRLF + CRLF)) {
                    break;
                }
                prev = b;
            }

            String[] headLines = head.toString("UTF-8").split(CRLF);
            if (headLines.length == 0 || headLines[0].trim().isEmpty()) return;
            String[] parts = headLines[0].split(" ");
            if (parts.length < 2) return;
            String method = parts[0];
            String path = parts[1];

            String peerToken = "";
            String originId = "unknown";
            String clientAppId = "";
            for (int i = 1; i < headLines.length; i++) {
                int colon = headLines[i].indexOf(':');
                if (colon <= 0) continue;
                String name = headLines[i].substring(0, colon).trim().toLowerCase();
                String value = headLines[i].substring(colon + 1).trim();
                if (name.equals("x-mc-token")) peerToken = value;
                if (name.equals("x-mc-origin")) originId = value;
                if (name.equals("appinstanceid")) clientAppId = value;
            }

            int contentLength = 0;
            for (int i = 1; i < headLines.length; i++) {
                String ln = headLines[i].toLowerCase();
                if (ln.startsWith("content-length:")) {
                    contentLength = Integer.parseInt(headLines[i].substring(15).trim());
                }
            }

            byte[] bodyBytes = new byte[contentLength];
            int read = 0;
            while (read < contentLength) {
                int n = raw.read(bodyBytes, read, contentLength - read);
                if (n < 0) break;
                read += n;
            }
            String body = new String(bodyBytes, 0, Math.max(read, 0), StandardCharsets.UTF_8);

            HttpResponse resp = route(method, path, body, peerToken, originId, originHost,
                    clientAppId);
            byte[] out = resp.body.getBytes(StandardCharsets.UTF_8);
            OutputStream os = s.getOutputStream();
            String headers = resp.statusLine + CRLF
                    + "Content-Type: application/json" + CRLF
                    + "Content-Length: " + out.length + CRLF
                    + "Connection: close" + CRLF
                    + CRLF;
            os.write(headers.getBytes(StandardCharsets.UTF_8));
            os.write(out);
            os.flush();
        } catch (Exception e) {
            Log.w(TAG, "request handling failed", e);
        } finally {
            try { s.close(); } catch (IOException ignored) {}
        }
    }

    private static final String CRLF = "\r\n";

    private static final class HttpResponse {
        final String statusLine;
        final String body;

        HttpResponse(String statusLine, String body) {
            this.statusLine = statusLine;
            this.body = body;
        }

        static HttpResponse ok(String body) {
            return new HttpResponse("HTTP/1.1 200 OK", body);
        }

        static HttpResponse badRequest(String message) {
            return new HttpResponse("HTTP/1.1 400 Bad Request", "{\"error\":\"" + message + "\"}");
        }

        static HttpResponse forbidden(String message) {
            return new HttpResponse("HTTP/1.1 403 Forbidden", "{\"error\":\"" + message + "\"}");
        }

        static HttpResponse notFound() {
            return new HttpResponse("HTTP/1.1 404 Not Found", "{\"error\":\"not found\"}");
        }
    }

    /**
     * POST /sync/trust. Validates the pairing code the peer read off this
     * device's screen, then records the peer as trusted so /sync/paste will
     * accept its uploads.
     */
    /**
     * Pulls the bytes of a file-backed item from the peer that sent it and
     * stores them under the same layout the other platforms use:
     * <userData>/<basePath>/<relativePath>.
     *
     * Runs on its own thread so the request that carried the item is not
     * held up by the transfer.
     */
    private void fetchFileInBackground(PasteItem item, PasteData data, String originHost) {
        final String appInstanceId = data.appInstanceId;
        Thread t = new Thread(new Runnable() {
            @Override
            public void run() {
                try {
                    Peer peer = KnownPeers.serviceAddress(
                            AppContext.get(), appInstanceId);
                    if (peer == null) {
                        // Fall back to the address the request came from; the
                        // port is ours, not the peer's, so only the host is
                        // useful here.
                        Log.w(TAG, "no known service address for " + appInstanceId);
                        return;
                    }
                    byte[] bytes = SyncClient.pullFile(peer.host, peer.port,
                            item.relativePath, item.basePath);
                    if (bytes == null) {
                        Log.w(TAG, "could not pull " + item.relativePath
                                + " from " + peer.host + ":" + peer.port);
                        return;
                    }
                    java.io.File root = AppPaths.userData();
                    if (root == null) {
                        Log.w(TAG, "no storage yet, cannot save " + item.relativePath);
                        return;
                    }
                    java.io.File target = new java.io.File(root,
                            FilePaths.joinRelative(item.basePath, item.relativePath));
                    java.io.File parent = target.getParentFile();
                    if (parent != null) parent.mkdirs();
                    java.io.FileOutputStream fos = new java.io.FileOutputStream(target);
                    fos.write(bytes);
                    fos.close();
                    Log.i(TAG, "pulled " + bytes.length + " bytes to " + target.getPath());
                    // The entry is already in the list; the bytes only now
                    // exist on disk, and the UI re-reads the store on its own
                    // poll, so the preview appears on the next tick.
                } catch (Exception e) {
                    Log.w(TAG, "fetch file failed", e);
                }
            }
        }, "pull-file");
        t.setDaemon(true);
        t.start();
    }

    /**
     * POST /sync/token. Returns the token this device issued to a peer it
     * already trusts, so a peer that lost it can recover on its own.
     */
    private HttpResponse handleTokenRequest(String body, String clientAppInstanceId) {
        try {
            JSONObject o = new JSONObject(body);
            String peerId = o.optString("appInstanceId", "");
            if (peerId.isEmpty()) peerId = clientAppInstanceId == null ? "" : clientAppInstanceId;
            if (peerId.isEmpty()
                    || (!PairingCode.get().isTrusted(peerId)
                        && !PeerTokens.hasToken(AppContext.get(), peerId))) {
                Log.w(TAG, "token request refused for " + peerId);
                return HttpResponse.forbidden("not paired");
            }
            String token = PeerTokens.issueIfNeeded(AppContext.get(), peerId);
            JSONObject resp = new JSONObject();
            resp.put("token", token);
            return HttpResponse.ok(resp.toString());
        } catch (Exception e) {
            Log.w(TAG, "token request failed", e);
            return HttpResponse.badRequest("malformed token request");
        }
    }

    private HttpResponse handleTrust(String body, String clientAppInstanceId,
                                     String originHost) {
        try {
            JSONObject o = new JSONObject(body);
            JSONObject pr = o.getJSONObject("pairingRequest");
            // Compare the code as text: reading it as an int would drop a 
            // leading zero and make a valid code look wrong.
            String submitted = pr.optString("token", "");

            PairingCode.VerifyResult vr = PairingCode.get().verify(submitted);
            if (!vr.valid) {
                String reason = vr.reason != null ? vr.reason : "invalid pairing code";
                Log.w(TAG, "trust rejected: " + reason);
                return HttpResponse.forbidden(reason);
            }

            // The body is the documented place; the header is a fallback for
            // peers that only send that. A peer keyed by anything else gets a
            // token it cannot use on the next /sync/paste.
            String peerId = o.optString("appInstanceId", "");
            if (peerId.isEmpty()) {
                peerId = clientAppInstanceId == null ? "" : clientAppInstanceId;
            }
            if (peerId.isEmpty()) {
                peerId = pr.optString("signPublicKey", "");
            }
            PairingCode.get().grant(peerId);
            Log.i(TAG, "trust granted to " + peerId);
            // Hand the peer a token it must present on every later
            // /sync/paste, /pull/paste and /pull/file call; that is what
            // actually gates the sync data.
            String token = PeerTokens.issueIfNeeded(AppContext.get(), peerId);
            // Record the peer so this device can push back. When the Mac
            // pairs by submitting our code, no row is created here, so the
            // relay has nothing to forward to and a copy made on the phone
            // never reaches it. The port is this app's default; discovery
            // corrects it when the peer advertises a different one.
            //
            // The token minted above must NOT go into the row's peerToken.
            // That field is the credential this device presents when it pushes
            // *out*, and it is the value the *peer* issued to us - which we do
            // not have at this point, because this peer paired by submitting
            // our code, not ours. Storing our own issued token here overwrote
            // the correct one whenever the peer had paired the other way
            // first, and every later push and file pull from this device was
            // then answered with 403 not paired. Peer.merge keeps an existing
            // token when the new value is empty, so recording "" preserves a
            // real credential instead of destroying it.
            if (originHost != null && !originHost.isEmpty()) {
                KnownPeers.record(AppContext.get(), peerId, originHost,
                        DEFAULT_PORT, peerId, "");
            }
            JSONObject resp = new JSONObject();
            try {
                resp.put("token", token);
            } catch (Exception ignored) {}
            return HttpResponse.ok(resp.toString());
        } catch (Exception e) {
            Log.w(TAG, "trust failed", e);
            return HttpResponse.badRequest("malformed trust request");
        }
    }

    /**
     * Checks the token against the identity the request claims, then falls
     * back to the peer at the request's source address.
     *
     * A relayed paste carries the <em>original</em> source in X-MC-Origin so
     * the next hop can skip it, but the token was issued to the <em>direct</em>
     * sender. Validating only against the header rejected every relayed item
     * with 403. The source address identifies the direct sender, and its token
     * is the one that was actually issued.
     */
    private static boolean isAuthorized(String token, String originId, String originHost) {
        if (PeerTokens.isValid(AppContext.get(), originId, token)) return true;
        if (token == null || token.isEmpty()) return false;
        if (originHost == null || originHost.isEmpty()) return false;

        for (Peer peer : KnownPeers.all(AppContext.get())) {
            if (!originHost.equals(peer.host)) continue;
            if (peer.appInstanceId != null && !peer.appInstanceId.isEmpty()
                    && PeerTokens.isValid(AppContext.get(), peer.appInstanceId, token)) {
                return true;
            }
            if (peer.deviceId != null && !peer.deviceId.isEmpty()
                    && PeerTokens.isValid(AppContext.get(), peer.deviceId, token)) {
                return true;
            }
        }
        return false;
    }

    private HttpResponse route(String method, String path, String body,
                               String peerToken, String originId, String originHost,
                               String clientAppInstanceId) {
        // Sync routes carry clipboard content: require a pairing token.
        // Discovery and pairing itself stay open.
        if ("/sync/paste".equals(path) || "/pull/paste".equals(path) || "/pull/file".equals(path)) {
            if (!isAuthorized(peerToken, originId, originHost)) {
                Log.w(TAG, "rejecting unauthenticated " + path + " from " + originId);
                return HttpResponse.forbidden("not paired");
            }
        }
        if ("GET".equals(method) && "/sync/syncInfo".equals(path)) {
            return HttpResponse.ok(SyncInfo.local(port).toString());
        }
        if ("GET".equals(method) && ("/sync/telnet".equals(path) || "/sync/heartbeat".equals(path))) {
            return HttpResponse.ok("\"ok\"");
        }
        if ("POST".equals(method) && "/sync/heartbeat/syncInfo".equals(path)) {
            return HttpResponse.ok("\"ok\"");
        }
        if ("GET".equals(method) && "/sync/showPairingCode".equals(path)) {
            // The code this device displays; a peer pairs by submitting it.
            return HttpResponse.ok("\"" + PairingCode.get().current() + "\"");
        }
        if ("GET".equals(method) && "/sync/showToken".equals(path)) {
            return HttpResponse.ok("\"\"");
        }
        if ("POST".equals(method) && "/sync/trust".equals(path)) {
            return handleTrust(body, clientAppInstanceId, originHost);
        }
        if ("POST".equals(method) && "/sync/token".equals(path)) {
            // A peer that lost the token this device issued it (its storage
            // was reset, or the app was reinstalled) can ask for it again.
            // Only a peer this device already trusts is answered, and the
            // token is not rotated: the peer that still holds it would be
            // locked out.
            return handleTokenRequest(body, clientAppInstanceId);
        }
        if ("POST".equals(method) && "/sync/paste".equals(path)) {
            try {
                JSONObject o = new JSONObject(body);
                PasteItem item = new PasteItem(o.optString("hash", ""), o.optLong("size", 0));
                item.text = o.optString("text", null);
                item.url = o.optString("url", null);
                item.html = o.optString("html", null);
                item.color = o.optString("color", null);
                // A peer that sends no hash leaves the entry without one, so
                // the duplicate check cannot match it against the local copy
                // the clipboard poll makes of the same content. Derive the
                // hash from the text when the peer omitted it.
                if ((item.hash == null || item.hash.isEmpty())
                        && (item.text != null || item.url != null)) {
                    item.hash = PasteItem.md5(item.text != null ? item.text : item.url);
                }
                // The file reference travels with the item. Without these the
                // entry arrives as an empty text item: the picture has no
                // address, the bytes are never fetched, and nothing lands in
                // the list. The peer may send the path either at the top
                // level or nested in pasteData.
                JSONObject nested = o.optJSONObject("pasteData");
                org.json.JSONArray rels = o.optJSONArray("relativePathList");
                if (rels == null && nested != null) rels = nested.optJSONArray("relativePathList");
                if (rels != null && rels.length() > 0) {
                    item.relativePath = rels.optString(0, null);
                }
                item.basePath = o.optString("basePath", null);
                if ((item.basePath == null || item.basePath.isEmpty()) && nested != null) {
                    item.basePath = nested.optString("basePath", null);
                }
                item.identifiers = o.optString("identifiers", null);
                if ((item.identifiers == null || item.identifiers.isEmpty()) && nested != null) {
                    item.identifiers = nested.optString("identifiers", null);
                }
                item.count = o.optInt("count", item.relativePath == null ? 0 : 1);
                PasteData d = new PasteData(
                        o.optLong("id", System.currentTimeMillis()), item, item.type());
                d.appInstanceId = o.optString("appInstanceId", "");
                // Learn the sender's identity from the payload: rows recorded
                // by the broadcast fallback carry no app instance id, and the
                // relay needs the right one to exclude the origin.
                if (!originHost.isEmpty()) {
                    KnownPeers.adoptPeerAppInstanceId(
                            AppContext.get(), originHost, port, d.appInstanceId);
                }
                d.favorite = o.optBoolean("favorite", false);
                d.source = o.optString("source", "");
                d.createTime = o.optLong("createTime", System.currentTimeMillis());
                d.remote = true;
                // The same paste can arrive twice: the device that made the copy
                // pushes it here, and another peer that also received it relays
                // it on. Without a check the list showed one copy as two
                // entries, and the clipboard was rewritten twice.
                boolean duplicate = false;
                synchronized (inbox) {
                    for (PasteData e : inbox) {
                        if (e.id == d.id) { duplicate = true; break; }
                        if (item.hash != null && item.hash.equals(e.hash)
                                && Math.abs(e.createTime - d.createTime) < 2000) {
                            duplicate = true;
                            break;
                        }
                    }
                }
                if (duplicate) {
                    Log.i(TAG, "dropping duplicate paste " + d.id);
                    return HttpResponse.ok("\"ok\"");
                }
                synchronized (inbox) { inbox.add(0, d); }
                // The pasteboard list is what the user sees, so a push lands
                // there too and survives a restart.
                PasteStore.get(AppContext.get()).add(d);
                // Parity with the Mac, whose enableClipboardRelay writes every
                // received paste to the system clipboard. Without this a copy
                // made on the desktop only reaches the list here, and pasting
                // somewhere else on the phone still gives the old contents.
                if (ClipboardStore.clipboardText(item) != null) {
                    ClipboardStore.get(AppContext.get()).write(d);
                }
                // A file-backed item only becomes usable once the bytes are
                // here, so fetch them from the peer that produced them. The
                // peer's real service port comes from the stored row: the
                // port on the wire is the sender's ephemeral source port.
                if (item.relativePath != null && !item.relativePath.isEmpty()) {
                    fetchFileInBackground(item, d, originHost);
                }
                PasteRelay.get().forward(AppContext.get(), d, originId);
            } catch (Exception ignored) {}
            return HttpResponse.ok("\"ok\"");
        }
        if ("POST".equals(method) && "/pull/paste".equals(path)) {
            JSONArray arr = new JSONArray();
            synchronized (inbox) {
                for (PasteData d : inbox) {
                    JSONObject o = new JSONObject();
                    try {
                        o.put("id", d.id);
                        o.put("appInstanceId", d.appInstanceId);
                        o.put("favorite", d.favorite);
                        o.put("pasteType", d.pasteType);
                        o.put("source", d.source);
                        o.put("size", d.size);
                        o.put("hash", d.hash);
                        o.put("createTime", d.createTime);
                        o.put("remote", true);
                        if (d.item != null) {
                            if (d.item.text != null) o.put("text", d.item.text);
                            if (d.item.url != null) o.put("url", d.item.url);
                            if (d.item.html != null) o.put("html", d.item.html);
                            if (d.item.color != null) o.put("color", d.item.color);
                        }
                    } catch (Exception ignored) {}
                    arr.put(o);
                }
            }
            return HttpResponse.ok(arr.toString());
        }
        if ("POST".equals(method) && "/pull/file".equals(path)) {
            try {
                JSONObject o = new JSONObject(body);
                String rel = o.optString("relativePath", "");
                if (rel.isEmpty()) return HttpResponse.badRequest("missing relativePath");
                // The sender may address bytes either as "<base>/<rel>" or
                // with the base passed separately (image items reference
                // paths under images/). FilePaths holds the join rule so the
                // macOS, Windows and Android servers resolve the same path.
                String base = o.optString("basePath", "");
                rel = FilePaths.joinRelative(base, rel);
                java.io.File root = AppPaths.userData();
                if (root == null) return HttpResponse.notFound();
                java.io.File target = new java.io.File(root, rel).getCanonicalFile();
                if (!FilePaths.isInside(root, target) || !target.exists()) {
                    return HttpResponse.notFound();
                }
                byte[] bytes = new byte[(int) target.length()];
                try (java.io.FileInputStream fis = new java.io.FileInputStream(target)) {
                    int off = 0;
                    while (off < bytes.length) {
                        int n = fis.read(bytes, off, bytes.length - off);
                        if (n < 0) break;
                        off += n;
                    }
                }
                JSONObject resp = new JSONObject();
                resp.put("fileName", target.getName());
                resp.put("base64", android.util.Base64.encodeToString(bytes, android.util.Base64.NO_WRAP));
                return HttpResponse.ok(resp.toString());
            } catch (Exception e) {
                return HttpResponse.badRequest(e.getMessage());
            }
        }
        return HttpResponse.notFound();
    }

    /** Local host addresses, mirrors NetworkInterfaceInfo.toHostInfo(). */
    static List<String> localAddresses() {
        List<String> out = new ArrayList<String>();
        try {
            Enumeration<NetworkInterface> ifs = NetworkInterface.getNetworkInterfaces();
            for (NetworkInterface nif : Collections.list(ifs)) {
                if (!nif.isUp() || nif.isLoopback()) continue;
                for (InetAddress addr : Collections.list(nif.getInetAddresses())) {
                    if (addr instanceof Inet4Address && !addr.isLoopbackAddress()) {
                        out.add(addr.getHostAddress());
                    }
                }
            }
        } catch (Exception ignored) {}
        return out;
    }
}
