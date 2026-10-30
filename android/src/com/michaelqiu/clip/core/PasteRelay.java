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
                for (KnownPeers.Peer p : KnownPeers.all(c)) {
                    // Peers are keyed by host:port, so compare against the app
                    // instance id recorded at pairing time. A legacy row with
                    // no recorded id falls back to the device id it was keyed by.
                    if (p.appInstanceId.isEmpty()
                            ? p.deviceId.equals(origin)
                            : p.appInstanceId.equals(origin)) {
                        continue;
                    }
                    SyncClient.pushPaste(p.host, p.port, item, origin);
                }
            }
        }, "paste-relay").start();
    }
}
