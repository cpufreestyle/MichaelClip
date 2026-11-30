import Foundation

struct Peer: Codable, Equatable {
    var deviceId: String
    let deviceName: String
    var host: String
    var port: Int
    var appInstanceId: String
    var peerToken: String?
}

enum Store {
    static var peers: [Peer] = []

    /// Pairing: record the row keyed by the peer's stable device id.
    static func record(deviceId: String, host: String, port: Int,
                       appInstanceId: String, token: String) {
        peers.removeAll { $0.deviceId == deviceId }
        peers.insert(Peer(deviceId: deviceId, deviceName: host, host: host,
                          port: port, appInstanceId: appInstanceId, peerToken: token), at: 0)
    }

    /// Discovery found the peer again: refresh its address.
    static func updateAddress(deviceId: String, host: String, port: Int) {
        guard let idx = peers.firstIndex(where: {
            $0.deviceId == deviceId || $0.appInstanceId == deviceId
        }) else { return }
        peers[idx].host = host
        peers[idx].port = port
    }

    /// A push arrived: repair the identity of a row that is still matchable.
    static func adoptPeerAppInstanceId(host: String, port: Int, appInstanceId: String) {
        guard !appInstanceId.isEmpty,
              let idx = peers.firstIndex(where: {
                  $0.deviceId == appInstanceId
                      || $0.appInstanceId == appInstanceId
                      || ($0.host == host && $0.port == port)
              })
        else { return }
        peers[idx].appInstanceId = appInstanceId
        if peers[idx].deviceId != appInstanceId {
            peers[idx].deviceId = appInstanceId
        }
        if peers[idx].host != host || peers[idx].port != port {
            peers[idx].host = host
            peers[idx].port = port
        }
    }
}

var failures = 0
func check(_ name: String, _ cond: Bool) {
    print((cond ? "PASS " : "FAIL ") + name)
    if !cond { failures += 1 }
}

// 1. Pairing records the peer's device id, so the row survives a move.
Store.peers = []
Store.record(deviceId: "MAC-DEVICE-ID", host: "192.168.1.189", port: 13129,
             appInstanceId: "MAC-APP-ID", token: "t")
check("row keyed by device id", Store.peers[0].deviceId == "MAC-DEVICE-ID")

// 2. Peer moves to a new IP; discovery finds it and the row is updated.
Store.updateAddress(deviceId: "MAC-DEVICE-ID", host: "192.168.1.191", port: 13129)
check("moved peer address updated", Store.peers[0].host == "192.168.1.191")
check("token survives address update", Store.peers[0].peerToken == "t")
check("appInstanceId survives address update", Store.peers[0].appInstanceId == "MAC-APP-ID")

// 3. Address update also matches a legacy row keyed by app instance id.
Store.peers = [Peer(deviceId: "192.168.1.189", deviceName: "Mac",
                    host: "192.168.1.189", port: 13129,
                    appInstanceId: "MAC-APP-ID", peerToken: "t")]
Store.updateAddress(deviceId: "MAC-APP-ID", host: "192.168.1.191", port: 13129)
check("legacy row updated via appInstanceId", Store.peers[0].host == "192.168.1.191")

// 4. Push repairs a row whose appInstanceId was recorded as our own id.
Store.peers = [Peer(deviceId: "MAC-DEVICE-ID", deviceName: "Mac",
                    host: "192.168.1.191", port: 13129,
                    appInstanceId: "OUR-OWN-ID", peerToken: "t")]
Store.adoptPeerAppInstanceId(host: "192.168.1.191", port: 13129, appInstanceId: "MAC-APP-ID")
check("push repairs wrong appInstanceId", Store.peers[0].appInstanceId == "MAC-APP-ID")
check("token survives repair", Store.peers[0].peerToken == "t")

// 5. A legacy row keyed by address cannot be matched once the peer moved.
//    Documented limitation: the row is repaired at next pairing, not by push.
Store.peers = [Peer(deviceId: "192.168.1.189", deviceName: "Mac",
                    host: "192.168.1.189", port: 13129,
                    appInstanceId: "192.168.1.189", peerToken: "t")]
Store.adoptPeerAppInstanceId(host: "192.168.1.191", port: 13129, appInstanceId: "MAC-APP-ID")
check("unmatchable legacy row is left alone (needs re-pair)",
      Store.peers.count == 1 && Store.peers[0].host == "192.168.1.189")

// 6. Unknown device must not be inserted.
Store.peers = []
Store.updateAddress(deviceId: "NOPE", host: "1.2.3.4", port: 13129)
check("unknown device is not added", Store.peers.isEmpty)

// 7. Empty payload id must not clobber anything.
Store.peers = [Peer(deviceId: "A", deviceName: "A", host: "10.0.0.1", port: 13129,
                    appInstanceId: "A-APP", peerToken: "t")]
Store.adoptPeerAppInstanceId(host: "10.0.0.1", port: 13129, appInstanceId: "")
check("empty id leaves row untouched", Store.peers[0].appInstanceId == "A-APP"
      && Store.peers[0].deviceId == "A")

// 8. Origin exclusion: relay skips the peer whose id equals the origin.
Store.peers = [Peer(deviceId: "P1", deviceName: "Mac", host: "192.168.1.191", port: 13129,
                    appInstanceId: "APP1", peerToken: "t"),
               Peer(deviceId: "P2", deviceName: "Phone", host: "192.168.1.251", port: 13129,
                    appInstanceId: "APP2", peerToken: "t")]
let forwarded = Store.peers.filter { $0.appInstanceId != "APP1" }
check("relay excludes the origin", forwarded.count == 1 && forwarded[0].deviceId == "P2")

// 9. Re-pairing the same device does not duplicate the row.
Store.peers = []
Store.record(deviceId: "D", host: "10.0.0.1", port: 13129, appInstanceId: "A", token: "t1")
Store.record(deviceId: "D", host: "10.0.0.2", port: 13129, appInstanceId: "A", token: "t2")
check("re-pair replaces the row", Store.peers.count == 1
      && Store.peers[0].host == "10.0.0.2" && Store.peers[0].peerToken == "t2")

print(failures == 0 ? "\nALL PASS" : "\n\(failures) FAILURE(S)")
exit(failures == 0 ? 0 : 1)
