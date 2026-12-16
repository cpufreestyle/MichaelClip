// Self-test for the macOS peer store.
//
// It compiles the REAL implementation, not a copy of it:
//
//   swiftc docs/selftest-knownpeers.swift \
//          macos/MichaelClip/Sync/KnownPeers.swift \
//          -o /tmp/mc-knownpeers && /tmp/mc-knownpeers
//
// An earlier version of this file carried its own `Peer` struct and a hand
// copied `Store` that reimplemented the pairing rules. That made it unable to
// fail: when the real KnownPeers was broken - the token mix-up that silently
// unpaired devices, and the relayed push that rewrote a peer's address - the
// test still reported ALL PASS, because it was asserting on the copy. Its
// green result is what let those two defects survive. Reproducing a rule in
// the test is not testing it.
//
// Storage is safe: a command-line binary has no bundle identifier, so
// UserDefaults.standard resolves to the executable's own argument domain and
// never touches the app's persisted pairing table. Verified before switching
// this file over (app domain md5 unchanged across a full record/read/forget
// cycle). reset() below still clears our own domain first, so a run cannot be
// influenced by leftovers from the previous one.

import Foundation

/// Empty the peer store for the process we are running in.
func reset() {
    for existing in KnownPeers.all { KnownPeers.forget(deviceId: existing.deviceId) }
}

func peer(_ deviceId: String, _ host: String, port: Int = 13129,
          appInstanceId: String = "", token: String? = "t") -> KnownPeers.Peer {
    KnownPeers.Peer(deviceId: deviceId,
                    deviceName: host,
                    host: host,
                    port: port,
                    appInstanceId: appInstanceId.isEmpty ? deviceId : appInstanceId,
                    peerToken: token)
}

@main
struct KnownPeersSelfTest {
    static func main() {
        var failures = 0
        func check(_ name: String, _ cond: Bool) {
            print((cond ? "PASS " : "FAIL ") + name)
            if !cond { failures += 1 }
        }

        // 1. Pairing keys the row by the peer's device id, so the row survives a move.
        reset()
        KnownPeers.record(peer("MAC-DEVICE-ID", "192.168.1.189", appInstanceId: "MAC-APP-ID"))
        check("row keyed by device id", KnownPeers.all.first?.deviceId == "MAC-DEVICE-ID")

        // 2. Peer moves to a new IP; discovery refreshes the address, nothing else is lost.
        KnownPeers.updateAddress(deviceId: "MAC-DEVICE-ID", host: "192.168.1.191", port: 13129)
        check("moved peer address updated", KnownPeers.all[0].host == "192.168.1.191")
        check("token survives address update", KnownPeers.all[0].peerToken == "t")
        check("appInstanceId survives address update", KnownPeers.all[0].appInstanceId == "MAC-APP-ID")

        // 3. Address update also matches a legacy row keyed by app instance id.
        reset()
        KnownPeers.record(peer("192.168.1.189", "192.168.1.189", appInstanceId: "MAC-APP-ID"))
        KnownPeers.updateAddress(deviceId: "MAC-APP-ID", host: "192.168.1.191", port: 13129)
        check("legacy row updated via appInstanceId", KnownPeers.all[0].host == "192.168.1.191")

        // 4. Android reports a device id that differs from the app instance id the row
        //    was paired under, so discovery must match on either. This is the phone
        //    reconnecting to Wi-Fi and the row staying on its dead IP.
        reset()
        KnownPeers.record(peer("37B95E3E-PHONE-APP", "172.16.20.134", appInstanceId: "37B95E3E-PHONE-APP"))
        KnownPeers.updateAddress(deviceId: "400d7bc2-phone-uuid", host: "172.16.20.252", port: 13129,
                                appInstanceId: "37B95E3E-PHONE-APP")
        check("discovery uuid follows the app-instance row",
              KnownPeers.all.count == 1 && KnownPeers.all[0].host == "172.16.20.252")

        // 5. A push repairs a row whose appInstanceId was recorded as our own id.
        reset()
        KnownPeers.record(peer("MAC-DEVICE-ID", "192.168.1.191", appInstanceId: "OUR-OWN-ID"))
        KnownPeers.adoptPeerAppInstanceId(host: "192.168.1.191", port: 13129, appInstanceId: "MAC-APP-ID")
        check("push repairs wrong appInstanceId", KnownPeers.all[0].appInstanceId == "MAC-APP-ID")
        check("token survives repair", KnownPeers.all[0].peerToken == "t")

        // 6. A push must NOT relocate the peer. The payload carries the paste's author,
        //    which for a relayed item is not the machine that connected, so learning the
        //    address here wrote "device A lives at B's IP" and later pushes to A went to
        //    B with B's token. Observed live: the Windows box at .249 ended up holding
        //    the phone's address and token and silently stopped receiving copies.
        reset()
        KnownPeers.record(peer("6786D96C-WIN", "172.16.20.249", appInstanceId: "6786D96C-WIN", token: "win-token"))
        KnownPeers.adoptPeerAppInstanceId(host: "172.16.20.252", port: 52134,
                                         appInstanceId: "6786D96C-WIN")
        check("relay keeps the discovered address", KnownPeers.all[0].host == "172.16.20.249")
        check("relay keeps the service port, not the ephemeral one", KnownPeers.all[0].port == 13129)
        check("relay keeps the peer's own token", KnownPeers.all[0].peerToken == "win-token")

        // 7. An unmatchable legacy row is left alone; it is repaired at re-pairing.
        reset()
        KnownPeers.record(peer("192.168.1.189", "192.168.1.189", appInstanceId: "192.168.1.189"))
        KnownPeers.adoptPeerAppInstanceId(host: "192.168.1.191", port: 13129, appInstanceId: "MAC-APP-ID")
        check("unmatchable legacy row is left alone (needs re-pair)",
              KnownPeers.all.count == 1 && KnownPeers.all[0].host == "192.168.1.189")

        // 8. Unknown device must not be inserted by an address update.
        reset()
        KnownPeers.updateAddress(deviceId: "NOPE", host: "1.2.3.4", port: 13129)
        check("unknown device is not added", KnownPeers.all.isEmpty)

        // 9. An empty payload id must not clobber anything.
        reset()
        KnownPeers.record(peer("A", "10.0.0.1", appInstanceId: "A-APP"))
        KnownPeers.adoptPeerAppInstanceId(host: "10.0.0.1", port: 13129, appInstanceId: "")
        check("empty id leaves row untouched",
              KnownPeers.all[0].appInstanceId == "A-APP" && KnownPeers.all[0].deviceId == "A")

        // 10. Re-pairing the same device replaces the row instead of duplicating it.
        reset()
        KnownPeers.record(peer("D", "10.0.0.1", appInstanceId: "A", token: "t1"))
        KnownPeers.record(peer("D", "10.0.0.2", appInstanceId: "A", token: "t2"))
        check("re-pair replaces the row",
              KnownPeers.all.count == 1 && KnownPeers.all[0].host == "10.0.0.2"
                  && KnownPeers.all[0].peerToken == "t2")

        // 11. A pairing that carries no token must not erase the credential we hold.
        //     handleTrust records the peer it just granted, and that path has no token
        //     to offer - so every inbound pairing used to silently unpair the device.
        reset()
        KnownPeers.record(peer("D", "10.0.0.1", appInstanceId: "A", token: "good"))
        KnownPeers.record(peer("D", "10.0.0.2", appInstanceId: "A", token: nil))
        check("record with no token keeps the held credential",
              KnownPeers.all.count == 1 && KnownPeers.all[0].peerToken == "good")
        KnownPeers.record(peer("D", "10.0.0.3", appInstanceId: "A", token: ""))
        check("record with an empty token keeps the held credential",
              KnownPeers.all[0].peerToken == "good")
        check("record with no token still takes the new address",
              KnownPeers.all[0].host == "10.0.0.3")

        // 12. A pairing response that simply carried no token must not blank a working
        //     credential either; unpairing is forget()'s job alone.
        KnownPeers.savePeerToken(host: "10.0.0.3", port: 13129, token: "", peerAppInstanceId: "A")
        check("empty savePeerToken does not erase", KnownPeers.all[0].peerToken == "good")
        KnownPeers.forget(deviceId: "A")
        check("forget does erase", KnownPeers.all.isEmpty)

        // 13. A machine paired twice ends up with two rows for one address. The token
        //     has to land on the row that identifies the peer, or the relay pushes
        //     through the tokenless one and every send is answered 403.
        reset()
        KnownPeers.record(peer("UNIT-no-token", "172.16.20.249", appInstanceId: "UNIT-no-token", token: nil))
        KnownPeers.record(peer("6786D96C", "172.16.20.249", appInstanceId: "6786D96C", token: nil))
        KnownPeers.savePeerToken(host: "172.16.20.249", port: 13129, token: "real", peerAppInstanceId: "6786D96C")
        let winRow = KnownPeers.all.first { $0.deviceId == "6786D96C" }
        check("token lands on the identified row", winRow?.peerToken == "real")
        check("the other row is untouched",
              KnownPeers.all.first { $0.deviceId == "UNIT-no-token" }?.peerToken == nil)

        // 14. The relay looks a peer up by the app instance id a push carries, and must
        //     get the service port back rather than an ephemeral one.
        reset()
        KnownPeers.record(peer("PHONE", "172.16.20.252", port: 13129, appInstanceId: "PHONE-APP"))
        let addr = KnownPeers.serviceAddress(forAppInstanceId: "PHONE-APP")
        check("service address resolved by app instance id",
              addr?.host == "172.16.20.252" && addr?.port == 13129)
        check("unknown app instance id resolves to nothing",
              KnownPeers.serviceAddress(forAppInstanceId: "GHOST") == nil)
        check("empty app instance id resolves to nothing",
              KnownPeers.serviceAddress(forAppInstanceId: "") == nil)

        // 15. appInstanceId(at:) is what the loopback guard consults to decide whether
        //     an address is this machine; it must prefer a real id over an address row.
        reset()
        KnownPeers.record(peer("10.0.0.9", "10.0.0.9", appInstanceId: "10.0.0.9"))
        check("address-keyed row reports its id", KnownPeers.appInstanceId(at: "10.0.0.9") == "10.0.0.9")
        KnownPeers.record(peer("ROW-2", "10.0.0.9", appInstanceId: "APP-AT-THAT-HOST"))
        check("a row with a real id wins over an address row",
              KnownPeers.appInstanceId(at: "10.0.0.9") == "APP-AT-THAT-HOST")

        reset()
        print(failures == 0 ? "\nALL PASS" : "\n\(failures) FAILURE(S)")
        exit(failures == 0 ? 0 : 1)
    }
}
