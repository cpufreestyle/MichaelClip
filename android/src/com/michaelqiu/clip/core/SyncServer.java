package com.michaelqiu.clip.core;

import android.util.Log;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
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
            BufferedReader in = new BufferedReader(new InputStreamReader(s.getInputStream(), StandardCharsets.UTF_8));
            String requestLine = in.readLine();
            if (requestLine == null) return;
            String[] parts = requestLine.split(" ");
            if (parts.length < 2) return;
            String method = parts[0];
            String path = parts[1];

            int contentLength = 0;
            String line;
            while ((line = in.readLine()) != null && !line.isEmpty()) {
                if (line.toLowerCase().startsWith("content-length:")) {
                    contentLength = Integer.parseInt(line.substring(15).trim());
                }
            }
            StringBuilder body = new StringBuilder();
            for (int i = 0; i < contentLength; i++) {
                int ch = in.read();
                if (ch < 0) break;
                body.append((char) ch);
            }

            String payload = route(method, path, body.toString());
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
        if ("GET".equals(method) && ("/sync/showToken".equals(path) || "/sync/showPairingCode".equals(path))) {
            return "";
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
