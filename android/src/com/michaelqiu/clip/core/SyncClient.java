package com.michaelqiu.clip.core;

import android.util.Log;

import org.json.JSONObject;

import java.io.BufferedReader;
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
            String token = KnownPeers.tokenFor(AppContext.get(), host, port);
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
                // The peer has no token for us: the pairing predates the token
                // exchange, or its store was cleared. Only a re-pair fixes it.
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
