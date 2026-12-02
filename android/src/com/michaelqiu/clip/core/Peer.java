package com.michaelqiu.clip.core;

/**
 * A device we have already paired with.
 *
 * Kept in its own file, free of Android imports, so the merge rules that
 * decide what a re-pair keeps and what it drops can be exercised by the JVM
 * self-test (docs/selftest-peerlist.java) against the real code.
 */
public final class Peer {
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

    /**
     * Merges a newly recorded peer into the list.
     *
     * The rules matter more than they look:
     *
     * - The recorded peer goes first, the others keep their order.
     * - A caller that has no identity or token must not wipe what an
     *   earlier pairing established. A peer that trusts our code creates a
     *   row for us with no token, and overwriting our row with that empty
     *   value silently unpaired us: every later push was rejected with 403
     *   and every pull of a file failed.
     * - The rows that are kept carry their identity and token too. Dropping
     *   them means recording one peer unpaired every other one.
     *
     * Android-free on purpose, so docs/selftest-peerlist.java can assert on
     * the real code.
     */
    public static java.util.List<Peer> merge(java.util.List<Peer> existing,
                                              String deviceId, String host, int port,
                                              String appInstanceId, String peerToken) {
        java.util.List<Peer> keep = new java.util.ArrayList<Peer>();
        Peer previous = null;
        for (Peer p : existing) {
            if (p.deviceId.equals(deviceId)) previous = p;
            else keep.add(p);
        }
        String id = (appInstanceId != null && !appInstanceId.isEmpty())
                ? appInstanceId
                : (previous != null ? previous.appInstanceId : "");
        String token = (peerToken != null && !peerToken.isEmpty())
                ? peerToken
                : (previous != null ? previous.peerToken : "");
        java.util.List<Peer> out = new java.util.ArrayList<Peer>();
        out.add(new Peer(deviceId, host, port, id, token));
        out.addAll(keep);
        return out;
    }
}
