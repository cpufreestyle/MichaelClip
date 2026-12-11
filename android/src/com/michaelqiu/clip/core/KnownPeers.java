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


    private KnownPeers() {}

    private static SharedPreferences prefs(Context c) {
        if (c == null) return null;
        try {
            return c.getApplicationContext()
                    .getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        } catch (Exception e) {
            return null;
        }
    }

    /** Most recently paired first. */
    public static java.util.List<Peer> all(Context c) {
        java.util.List<Peer> out = new java.util.ArrayList<Peer>();
        SharedPreferences p = prefs(c);
        if (p == null) return out;
        String raw = p.getString(KEY, "[]");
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
        java.util.List<Peer> merged =
                Peer.merge(all(c), deviceId, host, port, appInstanceId, peerToken);
        save(c, merged);
    }

    /**
     * Stores the token a peer gave us for requests to host:port.
     *
     * The row that carries the token is the one the push looks up, so the
     * token has to land on the row that matches the address — including a
     * row that has none yet, which is the case after the peer reissues it.
     */
    public static void saveToken(Context c, String host, int port, String token) {
        if (token == null || token.isEmpty()) return;
        java.util.List<Peer> peers = all(c);
        for (int i = 0; i < peers.size(); i++) {
            Peer p = peers.get(i);
            if (p.host.equals(host) && p.port == port) {
                // Peer is immutable, so the row is rebuilt. merge() keeps the
                // identity and the token when the new one is empty.
                peers.set(i, new Peer(p.deviceId, p.host, p.port,
                        p.appInstanceId, token));
                save(c, peers);
                return;
            }
        }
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
     * The address of a peer we have already seen, looked up by its app
     * instance id.
     *
     * The port that arrives with an inbound request is the sender's
     * ephemeral source port, never the port it listens on, so it cannot be
     * used to connect back. The stored row keeps the real service port that
     * discovery reported, and the app instance id identifies the row
     * unambiguously. Mirrors serviceAddress(forAppInstanceId:) on the
     * macOS side.
     */
    public static Peer serviceAddress(Context c, String appInstanceId) {
        if (appInstanceId == null || appInstanceId.isEmpty()) return null;
        for (Peer p : all(c)) {
            if (appInstanceId.equals(p.appInstanceId) || appInstanceId.equals(p.deviceId)) {
                if (p.host == null || p.host.isEmpty() || p.port <= 0) return null;
                return p;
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
                                     String host, int port, String appId) {
        if ((deviceId == null || deviceId.isEmpty())
                && (appId == null || appId.isEmpty())) return;
        java.util.List<Peer> current = all(c);
        // Rows keyed by device id match directly; rows recorded before
        // identity was stored are keyed by address and matched by their
        // app instance id instead.
        //
        // The discovered device id and the row's identity are different values
        // on Android: a peer advertises its device id as a lowercase UUID while
        // the row is keyed by its app instance id. Matching only on the device
        // id meant a peer that changed address - a phone reconnecting to Wi-Fi -
        // was never refreshed, and every push kept going to its dead IP.
        int target = -1;
        for (int i = 0; i < current.size(); i++) {
            Peer p = current.get(i);
            if ((deviceId != null && !deviceId.isEmpty()
                        && (p.deviceId.equals(deviceId) || p.appInstanceId.equals(deviceId)))
                    || (appId != null && !appId.isEmpty()
                        && (p.appInstanceId.equals(appId) || p.deviceId.equals(appId)))) {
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
