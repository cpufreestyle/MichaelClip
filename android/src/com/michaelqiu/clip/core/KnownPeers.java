package com.michaelqiu.clip.core;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONArray;
import org.json.JSONObject;

/**
 * Addresses of devices we have already paired with, so they stay reachable
 * when discovery is not: a router that blocks multicast, a sleeping peer,
 * or a dead mDNS daemon. Discovery stays the primary path; this is a
 * fallback and a place to retry.
 */
public final class KnownPeers {
    private static final String PREFS = "michaelclip.knownpeers";
    private static final String KEY = "peers";

    public static final class Peer {
        public final String deviceId;
        public final String host;
        public final int port;
        /** The peer's app instance id, used to exclude the origin on relay. */
        public final String appInstanceId;
        /** Token the peer issued us when we paired; empty for legacy rows. */
        public final String peerToken;

        Peer(String deviceId, String host, int port) {
            this(deviceId, host, port, "", "");
        }

        Peer(String deviceId, String host, int port, String appInstanceId) {
            this(deviceId, host, port, appInstanceId, "");
        }

        Peer(String deviceId, String host, int port, String appInstanceId, String peerToken) {
            this.deviceId = deviceId;
            this.host = host;
            this.port = port;
            this.appInstanceId = appInstanceId == null ? "" : appInstanceId;
            this.peerToken = peerToken == null ? "" : peerToken;
        }
    }

    private KnownPeers() {}

    private static SharedPreferences prefs(Context c) {
        return c.getApplicationContext()
                .getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    /** Most recently paired first. */
    public static java.util.List<Peer> all(Context c) {
        java.util.List<Peer> out = new java.util.ArrayList<Peer>();
        String raw = prefs(c).getString(KEY, "[]");
        try {
            JSONArray arr = new JSONArray(raw);
            for (int i = 0; i < arr.length(); i++) {
                JSONObject o = arr.getJSONObject(i);
                out.add(new Peer(o.getString("deviceId"),
                        o.getString("host"), o.getInt("port"),
                        o.optString("appInstanceId", ""),
                        o.optString("peerToken", "")));
            }
        } catch (Exception ignored) {}
        return out;
    }

    public static void record(Context c, String deviceId, String host, int port) {
        record(c, deviceId, host, port, "");
    }

    /** Records a peer together with the token it issued us at pairing time. */
    public static void record(Context c, String deviceId, String host, int port, String peerToken) {
        record(c, deviceId, host, port, "", peerToken);
    }

    public static void record(Context c, String deviceId, String host, int port,
                              String appInstanceId, String peerToken) {
        java.util.List<Peer> keep = new java.util.ArrayList<Peer>();
        for (Peer p : all(c)) {
            if (!p.deviceId.equals(deviceId)) keep.add(p);
        }
        JSONArray arr = new JSONArray();
        try {
            JSONObject first = new JSONObject();
            first.put("deviceId", deviceId);
            first.put("host", host);
            first.put("port", port);
            if (appInstanceId != null && !appInstanceId.isEmpty()) {
                first.put("appInstanceId", appInstanceId);
            }
            if (peerToken != null && !peerToken.isEmpty()) first.put("peerToken", peerToken);
            arr.put(first);
            for (Peer p : keep) {
                JSONObject o = new JSONObject();
                o.put("deviceId", p.deviceId);
                o.put("host", p.host);
                o.put("port", p.port);
                arr.put(o);
            }
        } catch (Exception ignored) {}
        prefs(c).edit().putString(KEY, arr.toString()).apply();
    }

    /** The token a peer gave us, for requests to host:port. Null when unknown. */
    public static String tokenFor(Context c, String host, int port) {
        for (Peer p : all(c)) {
            if (p.host.equals(host) && p.port == port && !p.peerToken.isEmpty()) {
                return p.peerToken;
            }
        }
        return null;
    }

    /**
     * Corrects the app instance id stored for a peer at host:port. Rows
     * recorded through the broadcast fallback have no id, and legacy rows may
     * hold our own; the relay compares against this field to exclude the
     * origin, so a wrong value sends every forwarded paste straight back.
     * A push carries the peer's real id, so the row repairs itself on use.
     */
    public static void adoptPeerAppInstanceId(Context c, String host, int port,
                                              String appInstanceId) {
        if (appInstanceId == null || appInstanceId.isEmpty()) return;
        java.util.List<Peer> current = all(c);
        int idx = -1;
        for (int i = 0; i < current.size(); i++) {
            Peer p = current.get(i);
            if (p.host.equals(host) && p.port == port) { idx = i; break; }
            // A peer that changed address is keyed by its device id, so the
            // incoming id itself identifies the row to repair.
            if (p.deviceId.equals(appInstanceId) || p.appInstanceId.equals(appInstanceId)) {
                idx = i;
                break;
            }
        }
        if (idx < 0) return;
        Peer p = current.get(idx);
        if (p.appInstanceId.equals(appInstanceId)) return;
        // Adopt the peer's real identity as the row key, so a legacy row
        // keyed by address can still be matched by later address updates.
        String rowId = p.deviceId.equals(appInstanceId) ? p.deviceId : appInstanceId;
        current.set(idx, new Peer(rowId, p.host, p.port, appInstanceId, p.peerToken));
        save(c, current);
        android.util.Log.i("KnownPeers", "peer at " + host + ":" + port
                + " identified as " + appInstanceId);
    }

    public static void forget(Context c, String deviceId) {
        PeerTokens.revoke(c, deviceId);
        JSONArray arr = new JSONArray();
        try {
            for (Peer p : all(c)) {
                if (p.deviceId.equals(deviceId)) continue;
                JSONObject o = new JSONObject();
                o.put("deviceId", p.deviceId);
                o.put("host", p.host);
                o.put("port", p.port);
                arr.put(o);
            }
        } catch (Exception ignored) {}
        prefs(c).edit().putString(KEY, arr.toString()).apply();
    }

    /**
     * Points a remembered row at a freshly discovered address. A Mac that
     * changes IP keeps the same device id, and the stale row otherwise makes
     * every push fail with a connection error until the user re-pairs.
     */
    public static void updateAddress(Context c, String deviceId,
                                     String host, int port) {
        if (deviceId == null || deviceId.isEmpty()) return;
        java.util.List<Peer> current = all(c);
        // Rows keyed by device id match directly; rows recorded before
        // identity was stored are keyed by address and matched by their
        // app instance id instead.
        int target = -1;
        for (int i = 0; i < current.size(); i++) {
            Peer p = current.get(i);
            if (p.deviceId.equals(deviceId) || p.appInstanceId.equals(deviceId)) {
                target = i;
                break;
            }
        }
        if (target < 0) return;
        Peer p = current.get(target);
        if (p.host.equals(host) && p.port == port) return;
        current.set(target, new Peer(p.deviceId, host, port, p.appInstanceId, p.peerToken));
        save(c, current);
        android.util.Log.i("KnownPeers", deviceId + " moved to " + host + ":" + port);
    }

    /** Persists the list in the order given, newest first. */
    private static void save(Context c, java.util.List<Peer> list) {
        JSONArray arr = new JSONArray();
        try {
            for (Peer p : list) {
                JSONObject o = new JSONObject();
                o.put("deviceId", p.deviceId);
                o.put("host", p.host);
                o.put("port", p.port);
                o.put("appInstanceId", p.appInstanceId);
                o.put("peerToken", p.peerToken);
                arr.put(o);
            }
        } catch (Exception ignored) {}
        prefs(c).edit().putString(KEY, arr.toString()).apply();
    }
}
