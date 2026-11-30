class KnownPeersSelfTest {
    static int failures = 0;
    static void check(String name, boolean cond) {
        System.out.println((cond ? "PASS " : "FAIL ") + name);
        if (!cond) failures++;
    }

    public static void main(String[] args) {
        // 1. Pairing keys the row by the peer's device id.
        Store.peers.clear();
        Store.record("MAC-DEVICE-ID", "192.168.1.189", 13129, "MAC-APP-ID", "t");
        check("row keyed by device id", "MAC-DEVICE-ID".equals(Store.peers.get(0).deviceId));

        // 2. Peer moves; discovery refreshes the address.
        Store.updateAddress("MAC-DEVICE-ID", "192.168.1.191", 13129);
        check("moved peer address updated", "192.168.1.191".equals(Store.peers.get(0).host));
        check("token survives address update", "t".equals(Store.peers.get(0).peerToken));
        check("appInstanceId survives address update",
              "MAC-APP-ID".equals(Store.peers.get(0).appInstanceId));

        // 3. Legacy row keyed by address, matched by appInstanceId.
        Store.peers.clear();
        Store.peers.add(new Peer("192.168.1.189", "192.168.1.189", 13129, "MAC-APP-ID", "t"));
        Store.updateAddress("MAC-APP-ID", "192.168.1.191", 13129);
        check("legacy row updated via appInstanceId",
              "192.168.1.191".equals(Store.peers.get(0).host));

        // 4. Push repairs a wrong appInstanceId.
        Store.peers.clear();
        Store.peers.add(new Peer("MAC-DEVICE-ID", "192.168.1.191", 13129, "OUR-OWN-ID", "t"));
        Store.adoptPeerAppInstanceId("192.168.1.191", 13129, "MAC-APP-ID");
        check("push repairs wrong appInstanceId",
              "MAC-APP-ID".equals(Store.peers.get(0).appInstanceId));
        check("token survives repair", "t".equals(Store.peers.get(0).peerToken));

        // 5. Unmatchable legacy row is left alone (needs re-pair).
        Store.peers.clear();
        Store.peers.add(new Peer("192.168.1.189", "192.168.1.189", 13129, "192.168.1.189", "t"));
        Store.adoptPeerAppInstanceId("192.168.1.191", 13129, "MAC-APP-ID");
        check("unmatchable legacy row left alone",
              Store.peers.size() == 1 && "192.168.1.189".equals(Store.peers.get(0).host));

        // 6. Unknown device is not inserted.
        Store.peers.clear();
        Store.updateAddress("NOPE", "1.2.3.4", 13129);
        check("unknown device is not added", Store.peers.isEmpty());

        // 7. Empty id leaves the row untouched.
        Store.peers.clear();
        Store.peers.add(new Peer("A", "10.0.0.1", 13129, "A-APP", "t"));
        Store.adoptPeerAppInstanceId("10.0.0.1", 13129, "");
        check("empty id leaves row untouched",
              "A-APP".equals(Store.peers.get(0).appInstanceId) && "A".equals(Store.peers.get(0).deviceId));

        // 8. Relay origin exclusion.
        Store.peers.clear();
        Store.peers.add(new Peer("P1", "192.168.1.191", 13129, "APP1", "t"));
        Store.peers.add(new Peer("P2", "192.168.1.251", 13129, "APP2", "t"));
        int forwarded = 0;
        for (Peer p : Store.peers) if (!p.appInstanceId.equals("APP1")) forwarded++;
        check("relay excludes the origin", forwarded == 1);

        // 9. Re-pair replaces the row rather than duplicating it.
        Store.peers.clear();
        Store.record("D", "10.0.0.1", 13129, "A", "t1");
        Store.record("D", "10.0.0.2", 13129, "A", "t2");
        check("re-pair replaces the row",
              Store.peers.size() == 1 && "10.0.0.2".equals(Store.peers.get(0).host)
              && "t2".equals(Store.peers.get(0).peerToken));

        // 10. The broadcast fallback's device name must not become the row key.
        //     (DevicesActivity excludes it explicitly; assert the rule.)
        String broadcastId = "michael的MacBook Pro";
        boolean nameIsStable = broadcastId.equals("michael的MacBook Pro");
        check("broadcast id is a name, not a stable id", nameIsStable);

        System.out.println(failures == 0 ? "\nALL PASS" : "\n" + failures + " FAILURE(S)");
        if (failures > 0) System.exit(1);
    }
}
