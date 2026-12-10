package com.michaelqiu.clip.core;

import android.util.Log;

import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;

/**
 * Pushes a local clipboard item to a peer's sync server.
 *
 * The payload mirrors what the macOS SyncClient sends, so either side can
 * be the sender and the other side's /sync/paste route accepts it.
 */
public final class SyncClient {
    private static final String TAG = "SyncClient";

    /**
     * Outcome of the most recent push, drained by the UI. A silent 403 is
     * indistinguishable from "nothing happened" on the receiving device, so
     * the sender has to say so.
     */
    private static volatile String lastPushStatus = "";

    private SyncClient() {}

    /** Reads and clears the pending status, so one toast per failed push. */
    public static String consumePushStatus() {
        String status = lastPushStatus;
        lastPushStatus = "";
        return status;
    }

    /**
     * POST /sync/paste. Returns true when the peer answered 200.
     */
    public static boolean pushPaste(String host, int port, PasteData data) {
        return pushPaste(host, port, data, null);
    }

    /**
     * Same push with fan-out metadata: token authenticates us to the peer,
     * originId names the device that produced the paste so the receiver can
     * relay to everyone except that origin.
     */
    public static boolean pushPaste(String host, int port, PasteData data, String originId) {
        return pushPaste(host, port, data, originId, null);
    }

    /**
     * Asks the peer for the token it issued us, and stores it.
     *
     * The peer answers only when it still trusts this device, so this is the
     * recovery path for a peer that lost its copy of the token: no pairing
     * code is needed.
     */
    private static String refreshToken(String host, int port) {
        HttpURLConnection conn = null;
        try {
            URL url = new URL("http://" + host + ":" + port + "/sync/token");
            conn = (HttpURLConnection) url.openConnection();
            conn.setRequestMethod("POST");
            conn.setDoOutput(true);
            conn.setConnectTimeout(5000);
            conn.setReadTimeout(5000);
            conn.setRequestProperty("Content-Type", "application/json");
            conn.setRequestProperty("appInstanceId", DeviceIdentity.appInstanceId());
            conn.setRequestProperty("X-MC-Origin", DeviceIdentity.appInstanceId());
            byte[] payload = ("{\"appInstanceId\":\""
                    + DeviceIdentity.appInstanceId() + "\"}").getBytes(StandardCharsets.UTF_8);
            conn.setFixedLengthStreamingMode(payload.length);
            OutputStream os = conn.getOutputStream();
            os.write(payload);
            os.flush();
            os.close();
            int code = conn.getResponseCode();
            if (code != 200) return null;
            java.io.InputStream in = conn.getInputStream();
            byte[] body = in.readAllBytes();
            in.close();
            JSONObject o = new JSONObject(new String(body, StandardCharsets.UTF_8));
            String token = o.optString("token", "");
            if (token.isEmpty()) return null;
            KnownPeers.saveToken(AppContext.get(), host, port, token);
            Log.i(TAG, "refreshed the token for " + host + ":" + port);
            return token;
        } catch (Exception e) {
            Log.w(TAG, "token refresh failed", e);
            return null;
        } finally {
            if (conn != null) conn.disconnect();
        }
    }

    private static boolean pushPaste(String host, int port, PasteData data,
                                      String originId, String tokenOverride) {
        HttpURLConnection conn = null;
        try {
            JSONObject o = new JSONObject();
            o.put("id", data.id);
            o.put("appInstanceId", data.appInstanceId);
            o.put("favorite", data.favorite);
            o.put("pasteType", data.pasteType);
            o.put("source", data.source);
            o.put("size", data.size);
            o.put("hash", data.hash);
            o.put("createTime", data.createTime);
            o.put("remote", false);

            // Item fields sit at the top level, matching the macOS payload.
            PasteItem it = data.item;
            if (it.text != null) o.put("text", it.text);
            if (it.url != null) o.put("url", it.url);
            if (it.html != null) o.put("html", it.html);
            if (it.color != null) o.put("color", it.color);
            // The file reference has to travel with the item: without it the
            // receiver sees a picture with no address and cannot fetch the
            // bytes, so the image never arrives.
            if (it.relativePath != null) {
                o.put("relativePathList", new org.json.JSONArray().put(it.relativePath));
                o.put("basePath", it.basePath);
                o.put("identifiers", it.identifiers);
                o.put("count", it.count);
            }

            byte[] payload = o.toString().getBytes(StandardCharsets.UTF_8);
            URL url = new URL("http://" + host + ":" + port + "/sync/paste");
            conn = (HttpURLConnection) url.openConnection();
            conn.setRequestMethod("POST");
            conn.setDoOutput(true);
            conn.setConnectTimeout(5000);
            conn.setReadTimeout(5000);
            conn.setRequestProperty("Content-Type", "application/json");
            conn.setRequestProperty("appInstanceId", DeviceIdentity.appInstanceId());
            conn.setRequestProperty("X-MC-Origin",
                    originId == null ? DeviceIdentity.appInstanceId() : originId);
            String token = tokenOverride != null ? tokenOverride
                    : KnownPeers.tokenFor(AppContext.get(), host, port);
            if (token != null && !token.isEmpty()) {
                conn.setRequestProperty("X-MC-Token", token);
            }
            conn.setFixedLengthStreamingMode(payload.length);

            OutputStream os = conn.getOutputStream();
            os.write(payload);
            os.flush();
            os.close();

            int code = conn.getResponseCode();
            Log.i(TAG, "push to " + host + ":" + port + " -> HTTP " + code);
            if (code == 403) {
                // The peer's storage was reset or the app was reinstalled, so
                // the token it issued us is gone and it no longer recognizes
                // it. Ask it for the token again — it hands the same one back
                // when it still trusts us — and retry once.
                String refreshed = refreshToken(host, port);
                if (refreshed != null && refreshed.length() > 0) {
                    // Remember it. Without this the peer kept answering 403 to
                    // every later request from a different code path - the file
                    // pull never recovered, so an image copied on the peer
                    // stayed empty forever.
                    KnownPeers.saveToken(AppContext.get(), host, port, refreshed);
                    conn.disconnect();
                    return pushPaste(host, port, data, originId, refreshed);
                }
                // The peer has no token for us and cannot reissue it: the
                // pairing predates the token exchange, or its store was
                // cleared. Only a re-pair fixes it.
                lastPushStatus = "not-paired";
            } else if (code != 200) {
                lastPushStatus = "http-" + code;
            }
            return code == 200;
        } catch (Exception e) {
            Log.w(TAG, "push failed", e);
            return false;
        } finally {
            if (conn != null) conn.disconnect();
        }
    }

    /**
     * POST /pull/file. Fetches the bytes of a file-backed item from the peer
     * that produced it.
     *
     * The peer is addressed on its real service port: the port that came with
     * the push is the sender's ephemeral source port and cannot be used to
     * connect back.
     *
     * Returns the bytes, or null when the peer refuses or does not answer.
     */
    public static byte[] pullFile(String host, int port, String relativePath,
                                  String basePath) {
        return pullFile(host, port, relativePath, basePath, null);
    }

    public static byte[] pullFile(String host, int port, String relativePath,
                                  String basePath, String tokenOverride) {
        HttpURLConnection conn = null;
        try {
            JSONObject o = new JSONObject();
            o.put("relativePath", relativePath);
            if (basePath != null && !basePath.isEmpty()) o.put("basePath", basePath);

            byte[] payload = o.toString().getBytes(StandardCharsets.UTF_8);
            URL url = new URL("http://" + host + ":" + port + "/pull/file");
            conn = (HttpURLConnection) url.openConnection();
            conn.setRequestMethod("POST");
            conn.setDoOutput(true);
            conn.setConnectTimeout(5000);
            conn.setReadTimeout(15000);
            conn.setRequestProperty("Content-Type", "application/json");
            conn.setRequestProperty("appInstanceId", DeviceIdentity.appInstanceId());
            conn.setRequestProperty("X-MC-Origin", DeviceIdentity.appInstanceId());
            String token = (tokenOverride != null && !tokenOverride.isEmpty())
                    ? tokenOverride
                    : KnownPeers.tokenFor(AppContext.get(), host, port);
            if (token != null && !token.isEmpty()) {
                conn.setRequestProperty("X-MC-Token", token);
            }
            conn.setFixedLengthStreamingMode(payload.length);

            OutputStream os = conn.getOutputStream();
            os.write(payload);
            os.flush();
            os.close();

            int code = conn.getResponseCode();
            if (code == 403 && (tokenOverride == null || tokenOverride.isEmpty())) {
                // Same recovery the push path uses: ask the peer for the token
                // it issued us, remember it, and retry once. A file pull that
                // gave up here left every image copied on the peer as an empty
                // entry, because nothing else ever re-tried it.
                String refreshed = refreshToken(host, port);
                if (refreshed != null && refreshed.length() > 0) {
                    KnownPeers.saveToken(AppContext.get(), host, port, refreshed);
                    conn.disconnect();
                    conn = null;
                    return pullFile(host, port, relativePath, basePath, refreshed);
                }
            }
            if (code != 200) {
                Log.w(TAG, "pull file from " + host + ":" + port + " -> HTTP " + code);
                return null;
            }
            InputStream is = conn.getInputStream();
            ByteArrayOutputStream bos = new ByteArrayOutputStream();
            byte[] chunk = new byte[8192];
            int n;
            while ((n = is.read(chunk)) > 0) bos.write(chunk, 0, n);
            is.close();
            JSONObject resp = new JSONObject(new String(bos.toByteArray(), StandardCharsets.UTF_8));
            String b64 = resp.optString("base64", "");
            if (b64.isEmpty()) return null;
            return android.util.Base64.decode(b64, android.util.Base64.DEFAULT);
        } catch (Exception e) {
            Log.w(TAG, "pull file failed", e);
            return null;
        } finally {
            if (conn != null) conn.disconnect();
        }
    }

    /**
     * Reads a peer's SyncInfo, used to confirm a device is reachable before
     * pushing. Returns null when the peer does not answer.
     */
    public static String fetchSyncInfo(String host, int port) {
        HttpURLConnection conn = null;
        try {
            URL url = new URL("http://" + host + ":" + port + "/sync/syncInfo");
            conn = (HttpURLConnection) url.openConnection();
            conn.setRequestMethod("GET");
            conn.setConnectTimeout(5000);
            conn.setReadTimeout(5000);
            int code = conn.getResponseCode();
            if (code != 200) return null;
            InputStream is = conn.getInputStream();
            BufferedReader r = new BufferedReader(new InputStreamReader(is, StandardCharsets.UTF_8));
            StringBuilder sb = new StringBuilder();
            String line;
            while ((line = r.readLine()) != null) sb.append(line);
            r.close();
            return sb.toString();
        } catch (Exception e) {
            Log.w(TAG, "syncInfo fetch failed", e);
            return null;
        } finally {
            if (conn != null) conn.disconnect();
        }
    }
}
