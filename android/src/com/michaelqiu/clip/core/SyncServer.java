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

            String payload = route(method, path, body);
            byte[] out = payload.getBytes(StandardCharsets.UTF_8);
            OutputStream os = s.getOutputStream();
            String headers = "HTTP/1.1 200 OK" + CRLF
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

    /**
     * POST /sync/trust. Validates the pairing code the peer read off this
     * device's screen, then records the peer as trusted so /sync/paste will
     * accept its uploads.
     */
    private String handleTrust(String body) {
        try {
            JSONObject o = new JSONObject(body);
            JSONObject pr = o.getJSONObject("pairingRequest");
            // Compare the code as text: reading it as an int would drop a 
            // leading zero and make a valid code look wrong.
            String submitted = pr.optString("token", "");

            if (!PairingCode.get().current().equals(submitted)) {
                Log.w(TAG, "trust rejected: wrong pairing code");
                return "{\"error\":\"invalid pairing code\"}";
            }

            String peerId = o.optString("appInstanceId", "");
            if (peerId.isEmpty()) {
                peerId = pr.optString("signPublicKey", "");
            }
            PairingCode.get().grant(peerId);
            Log.i(TAG, "trust granted to " + peerId);
            return "\"ok\"";
        } catch (Exception e) {
            Log.w(TAG, "trust failed", e);
            return "{\"error\":\"malformed trust request\"}";
        }
    }

    private String route(String method, String path, String body) {
        if ("GET".equals(method) && "/sync/syncInfo".equals(path)) {
            return SyncInfo.local(port).toString();
        }
        if ("GET".equals(method) && ("/sync/telnet".equals(path) || "/sync/heartbeat".equals(path))) {
            return "\"ok\"";
        }
        if ("POST".equals(method) && "/sync/heartbeat/syncInfo".equals(path)) {
            return "\"ok\"";
        }
        if ("GET".equals(method) && "/sync/showPairingCode".equals(path)) {
            // The code this device displays; a peer pairs by submitting it.
            return "\"" + PairingCode.get().current() + "\"";
        }
        if ("GET".equals(method) && "/sync/showToken".equals(path)) {
            return "";
        }
        if ("POST".equals(method) && "/sync/trust".equals(path)) {
            return handleTrust(body);
        }
        if ("POST".equals(method) && "/sync/paste".equals(path)) {
            try {
                JSONObject o = new JSONObject(body);
                PasteItem item = new PasteItem(o.optString("hash", ""), o.optLong("size", 0));
                item.text = o.optString("text", null);
                item.url = o.optString("url", null);
                item.html = o.optString("html", null);
                item.color = o.optString("color", null);
                PasteData d = new PasteData(
                        o.optLong("id", System.currentTimeMillis()), item, item.type());
                d.appInstanceId = o.optString("appInstanceId", "");
                d.favorite = o.optBoolean("favorite", false);
                d.source = o.optString("source", "");
                d.createTime = o.optLong("createTime", System.currentTimeMillis());
                d.remote = true;
                synchronized (inbox) { inbox.add(0, d); }
                // The pasteboard list is what the user sees, so a push lands
                // there too and survives a restart.
                PasteStore.get(AppContext.get()).add(d);
            } catch (Exception ignored) {}
            return "\"ok\"";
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
            return arr.toString();
        }
        return "{\"error\":\"not found\"}";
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
