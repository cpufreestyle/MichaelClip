package com.michaelqiu.clip.core;

import android.content.Context;

/**
 * Fan-out: when a paste arrives from one peer, forward it to every other
 * paired peer so a Mac-to-phone push also reaches the watch. One hop only:
 * the origin is excluded so the item never loops, and each receiver's
 * duplicate check drops the copy it gets back.
 */
public final class PasteRelay {
    private static final PasteRelay INSTANCE = new PasteRelay();
    public static PasteRelay get() { return INSTANCE; }
    private PasteRelay() {}

    public void forward(final Context c, final PasteData item, final String originId) {
        new Thread(new Runnable() {
            @Override
            public void run() {
                final String origin = (originId == null || originId.isEmpty())
                        ? item.appInstanceId : originId;
                // A row can point at this very device: pairing recorded from a
                // push this phone sent to itself, or a stale entry that carries
                // one of our own addresses. Pushing through it makes us a remote
                // peer of ourselves — our server accepts the item, files it as a
                // paste that came from somewhere else, and relays it out again,
                // so each real peer receives the same copy twice. Skip those
                // rows; they can only echo.
                java.util.List<String> local = SyncServer.localAddresses();
                String ownId = DeviceIdentity.appInstanceId();
                // One delivery per machine, not per row: pairing can leave
                // several rows for the same address, and pushing per row sent
                // the same copy to that machine once for every row it had. A
                // row carrying a token always wins over one without, so
                // collapsing never loses the credentials needed to push.
                java.util.LinkedHashMap<String, Peer> targets =
                        new java.util.LinkedHashMap<String, Peer>();
                for (Peer p : KnownPeers.all(c)) {
                    if (p.host == null || p.host.isEmpty()
                            || "127.0.0.1".equals(p.host)
                            || local.contains(p.host)) {
                        continue;
                    }
                    if (ownId.equals(p.appInstanceId) || ownId.equals(p.deviceId)) {
                        continue;
                    }
                    // Peers are keyed by host:port, so compare against the app
                    // instance id recorded at pairing time. A legacy row with
                    // no recorded id falls back to the device id it was keyed by.
                    if (p.appInstanceId.isEmpty()
                            ? p.deviceId.equals(origin)
                            : p.appInstanceId.equals(origin)) {
                        continue;
                    }
                    String key = p.host + ":" + p.port;
                    Peer seen = targets.get(key);
                    if (seen == null
                            || (seen.peerToken.isEmpty() && !p.peerToken.isEmpty())) {
                        targets.put(key, p);
                    }
                }
                for (Peer p : targets.values()) {
                    SyncClient.pushPaste(p.host, p.port, item, origin);
                }
            }
        }, "paste-relay").start();
    }
}
