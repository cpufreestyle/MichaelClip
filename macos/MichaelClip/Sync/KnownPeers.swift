import Foundation

// MARK: - Known peers, mirrors com.crosspaste.paste.SyncRuntimeInfoEntity
// Addresses of devices we have already paired with, so they stay reachable
// even when discovery is temporarily unavailable (router multicast isolation,
// a sleeping phone, or a dead mDNS daemon). Discovery remains the primary
// path; this is only a fallback and a place to retry.
enum KnownPeers {
    struct Peer: Codable, Equatable {
        /// Stable identity of the peer. Mutable because pairings made before
        /// identity was recorded keyed the row by its address, and the first
        /// push from that peer carries the real id to replace it with.
        var deviceId: String
        let deviceName: String
        var host: String
        var port: Int
        /// The peer's own app instance id. Mutable because pairings recorded
        /// before the relay fix stored our own id here; a push carries the
        /// peer's real one, so the record repairs itself on first use.
        var appInstanceId: String
        /// Token the peer issued us when we paired with it. Empty for legacy
        /// entries recorded before peer tokens existed; those peers must
        /// re-pair before we can push to them again.
        var peerToken: String?
    }

    private static let key = "mc.knownPeers"

    static var all: [Peer] {
        guard let data = UserDefaults.standard.data(forKey: key),
              let decoded = try? JSONDecoder().decode([Peer].self, from: data)
        else { return [] }
        return decoded
    }

    static func record(_ peer: Peer) {
        // A caller that carries no token must not wipe what an earlier pairing
        // established. Dropping the old row outright silently unpaired devices:
        // handleTrust records the peer it just granted, and that path has no
        // token to offer (the token it mints is for the peer's inbound requests,
        // not ours), so every inbound pairing from a peer erased the credential
        // this device uses to push back to it, and all later pushes were
        // answered 403. Mirrors Android's Peer.merge.
        let previous = all.first { $0.deviceId == peer.deviceId }
        var incoming = peer
        if (incoming.peerToken ?? "").isEmpty, let held = previous?.peerToken, !held.isEmpty {
            incoming.peerToken = held
        }
        if incoming.appInstanceId.isEmpty, let held = previous?.appInstanceId, !held.isEmpty {
            incoming.appInstanceId = held
        }
        var list = all.filter { $0.deviceId != peer.deviceId }
        list.insert(incoming, at: 0)
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
    }

    /// Stores (or clears) the token a peer issued us at pairing time.
    static func savePeerToken(host: String, port: Int, token: String,
                              peerAppInstanceId: String = "") {
        let rows = all
        // Prefer the row that identifies the peer, so the token lands on the
        // same row the relay later pushes through. Matching on address alone
        // put it on whichever row came first, which for a machine paired
        // twice was the one without a token.
        let idx: Int?
        if !peerAppInstanceId.isEmpty,
           let byId = rows.firstIndex(where: {
               $0.deviceId == peerAppInstanceId || $0.appInstanceId == peerAppInstanceId
           }) {
            idx = byId
        } else {
            idx = rows.firstIndex(where: {
                $0.host == host && $0.port == port && $0.peerToken?.isEmpty != false
            }) ?? rows.firstIndex(where: { $0.host == host && $0.port == port })
        }
        guard let idx else { return }
        // An empty token is "nothing to record", not "erase what we hold".
        // Unpairing is forget()'s job; a pairing response that simply carried no
        // token used to blank a working credential here and leave the device
        // permanently 403.
        guard !token.isEmpty else { return }
        var list = all
        list[idx].peerToken = token
        // Record the identity alongside the token, so a later lookup by
        // address can find the token even if the address changed.
        if !peerAppInstanceId.isEmpty {
            if list[idx].deviceId != peerAppInstanceId {
                list[idx].deviceId = peerAppInstanceId
            }
            list[idx].appInstanceId = peerAppInstanceId
        }
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
    }

    /// The app instance id recorded for a peer at this address.
    static func appInstanceId(at host: String) -> String {
        let rows = all.filter { $0.host == host }
        for row in rows where !row.appInstanceId.isEmpty {
            return row.appInstanceId
        }
        return rows.first?.deviceId ?? ""
    }

    /// Corrects the app instance id stored for a peer found at host:port.
    /// Pairings recorded before the relay fix stored our own id there, which
    /// made the origin exclusion never match. A push carries the peer's real
    /// id, so the record repairs itself the first time it is used.
    static func adoptPeerAppInstanceId(host: String, port: Int, appInstanceId: String) {
        guard !appInstanceId.isEmpty,
              let idx = all.firstIndex(where: {
                  // The id in the payload is the peer's own, so it identifies
                  // the row directly. The address is the fallback for rows
                  // recorded before any identity was stored, which only match
                  // while the peer has not moved.
                  $0.deviceId == appInstanceId
                      || $0.appInstanceId == appInstanceId
                      || ($0.host == host && $0.port == port)
              })
        else { return }
        var list = all
        list[idx].appInstanceId = appInstanceId
        // Re-key a legacy row from its address to the peer's identity, so
        // later address updates and origin exclusion both match.
        if list[idx].deviceId != appInstanceId {
            list[idx].deviceId = appInstanceId
        }
        // The push proves where the peer is now, but only the host: the port
        // on an inbound request is the client's ephemeral source port, not the
        // peer's listening port. Overwriting the stored service port with it
        // left the row pointing at a port nothing listens on, so later
        // callbacks to that peer could never connect. The real port is
        // refreshed by discovery instead.
        //
        // The address is deliberately NOT taken from the request.
        //
        // The id in the payload is the paste's *author*, which for a relayed
        // item is not the machine that just connected to us. Learning the
        // address here therefore wrote "device A lives at B's IP" every time a
        // copy was relayed through a third device, and later pushes aimed at A
        // went to B - carrying B's token, which A rejected. Observed directly:
        // the row for the Windows box at 172.16.20.249 ended up holding the
        // phone's address and the phone's token, and the Windows box silently
        // stopped receiving copies.
        //
        // Addresses belong to the discovery layer instead, which knows the
        // endpoint it actually resolved (KnownPeers.updateAddress).
        // Re-keying identity and keeping the stored token, below, is all this
        // function does.
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
        NSLog("MichaelClip: peer at \(host):\(port) identified as \(appInstanceId)")
    }

    /// Updates just the address of an existing entry, keeping the rest intact.
    static func updateAddress(deviceId: String, host: String, port: Int,
                              appInstanceId discoveredAppId: String = "") {
        // Match by device id, and fall back to app instance id: pairings made
        // before identity was recorded keyed the row by its address.
        //
        // The two identifiers are not interchangeable. A row is usually keyed by
        // the peer's app instance id, while discovery reports the peer's device
        // id, which is a different value on Android (a lowercase UUID against the
        // upper-cased app instance id). Matching on the device id alone meant a
        // peer that changed address - a phone reconnecting to Wi-Fi - was never
        // refreshed, and every push kept going to its dead IP while discovery
        // showed the live one.
        guard let idx = all.firstIndex(where: {
            $0.deviceId == deviceId
                || $0.appInstanceId == deviceId
                || (!discoveredAppId.isEmpty
                    && ($0.appInstanceId == discoveredAppId || $0.deviceId == discoveredAppId))
        }) else { return }
        var list = all
        list[idx].host = host
        list[idx].port = port
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
        NSLog("MichaelClip: peer \(deviceId) moved to \(host):\(port)")
    }

    /// The address a peer serves its sync API on, looked up by the app
    /// instance id a push carries.
    ///
    /// The port that comes with an inbound request is the client's ephemeral
    /// TCP source port, never the peer's listening port, so it cannot be
    /// used to reach back. The stored row keeps the real service port that
    /// discovery reported, and the app instance id identifies the row
    /// unambiguously.
    static func serviceAddress(forAppInstanceId appInstanceId: String)
        -> (host: String, port: Int)? {
        guard !appInstanceId.isEmpty else { return nil }
        guard let peer = all.first(where: {
            $0.appInstanceId == appInstanceId || $0.deviceId == appInstanceId
        }) else { return nil }
        guard !peer.host.isEmpty, peer.port > 0 else { return nil }
        return (peer.host, peer.port)
    }

    static func forget(deviceId: String) {
        // Match on either identity, like updateAddress does. Rows paired before
        // identity was recorded are keyed by the peer's app instance id, while
        // discovery reports its device id; they differ on Android. Filtering on
        // deviceId alone left those rows still paired after a "forget", so the
        // held credential survived and the device kept receiving our copies.
        let list = all.filter { $0.deviceId != deviceId && $0.appInstanceId != deviceId }
        if let data = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(data, forKey: key)
        }
    }
}
