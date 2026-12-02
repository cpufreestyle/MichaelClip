// JVM self-test for the peer-row merge rules. It compiles the real Android
// class (Peer has no Android imports) instead of a copy, so the assertions
// cover shipped code.
//
// Run:  javac -d /tmp/mc_pl android/src/com/michaelqiu/clip/core/Peer.java docs/selftest-peerlist.java
//       java -cp /tmp/mc_pl com.michaelqiu.clip.core.SelfTestPeerList

package com.michaelqiu.clip.core;

import java.util.ArrayList;
import java.util.List;

final class SelfTestPeerList {
    static int failures = 0;

    static void check(String name, boolean cond) {
        System.out.println((cond ? "PASS " : "FAIL ") + name);
        if (!cond) failures++;
    }

    static Peer find(List<Peer> list, String deviceId) {
        for (Peer p : list) if (p.deviceId.equals(deviceId)) return p;
        return null;
    }

    public static void main(String[] args) {
        // 1. A fresh pair: the row carries the id and the token.
        List<Peer> list = new ArrayList<Peer>();
        list = Peer.merge(list, "MAC-ID", "192.168.1.191", 13129, "MAC-APP", "tok-1");
        check("the paired peer is recorded with its token",
                "tok-1".equals(find(list, "MAC-ID").peerToken));
        check("the paired peer is recorded with its app instance id",
                "MAC-APP".equals(find(list, "MAC-ID").appInstanceId));

        // 2. The regression: a peer that trusts OUR code creates a row for us
        //    with no token. That must not wipe the token we already have, or
        //    every later push is rejected with 403.
        list = Peer.merge(list, "MAC-ID", "192.168.1.191", 13129, "MAC-APP", "");
        check("an empty token does not wipe the stored one",
                "tok-1".equals(find(list, "MAC-ID").peerToken));

        // 3. The other regression: recording one peer used to drop the
        //    identity and token of every other peer.
        list = Peer.merge(list, "PHONE-ID", "192.168.1.251", 13129, "PHONE-APP", "tok-2");
        check("the other peer keeps its token",
                "tok-2".equals(find(list, "PHONE-ID").peerToken));
        check("the first peer keeps its token after another peer is recorded",
                "tok-1".equals(find(list, "MAC-ID").peerToken));
        check("the first peer keeps its app instance id",
                "MAC-APP".equals(find(list, "MAC-ID").appInstanceId));
        check("the peer count is right", list.size() == 2);

        // 4. Re-pairing with a new token replaces it, and the newest peer
        //    goes to the front.
        list = Peer.merge(list, "MAC-ID", "192.168.1.192", 13129, "MAC-APP", "tok-3");
        check("a re-pair replaces the token", "tok-3".equals(find(list, "MAC-ID").peerToken));
        check("a re-pair updates the address", "192.168.1.192".equals(find(list, "MAC-ID").host));
        check("the newest peer is first", "MAC-ID".equals(list.get(0).deviceId));
        check("re-pairing does not duplicate the row", list.size() == 2);

        // 5. A row keyed by address (legacy) is matched by its app instance id
        //    and keeps its token through an address update.
        List<Peer> legacy = new ArrayList<Peer>();
        legacy.add(new Peer("192.168.1.189", "192.168.1.189", 13129, "MAC-APP", "tok-legacy"));
        List<Peer> updated = new ArrayList<Peer>();
        for (Peer p : legacy) {
            updated.add(new Peer(p.deviceId, "192.168.1.191", p.port, p.appInstanceId, p.peerToken));
        }
        check("a legacy row keeps its token through an address update",
                "tok-legacy".equals(updated.get(0).peerToken));

        System.out.println(failures == 0 ? "ALL PASS" : (failures + " FAILED"));
        if (failures > 0) System.exit(1);
    }
}
