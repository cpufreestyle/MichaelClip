import java.util.ArrayList;
import java.util.List;

/** Mirrors the Android KnownPeers self-heal rules, minus SharedPreferences. */
public final class Store {
    public static List<Peer> peers = new ArrayList<Peer>();

    public static void record(String deviceId, String host, int port,
                              String appInstanceId, String peerToken) {
        List<Peer> keep = new ArrayList<Peer>();
        for (Peer p : peers) if (!p.deviceId.equals(deviceId)) keep.add(p);
        keep.add(0, new Peer(deviceId, host, port, appInstanceId, peerToken));
        peers = keep;
    }

    public static void updateAddress(String deviceId, String host, int port) {
        if (deviceId == null || deviceId.isEmpty()) return;
        int target = -1;
        for (int i = 0; i < peers.size(); i++) {
            Peer p = peers.get(i);
            if (p.deviceId.equals(deviceId) || p.appInstanceId.equals(deviceId)) {
                target = i; break;
            }
        }
        if (target < 0) return;
        Peer p = peers.get(target);
        if (p.host.equals(host) && p.port == port) return;
        peers.set(target, new Peer(p.deviceId, host, port, p.appInstanceId, p.peerToken));
    }

    public static void adoptPeerAppInstanceId(String host, int port, String appInstanceId) {
        if (appInstanceId == null || appInstanceId.isEmpty()) return;
        int idx = -1;
        for (int i = 0; i < peers.size(); i++) {
            Peer p = peers.get(i);
            if (p.host.equals(host) && p.port == port) { idx = i; break; }
            if (p.deviceId.equals(appInstanceId) || p.appInstanceId.equals(appInstanceId)) {
                idx = i; break;
            }
        }
        if (idx < 0) return;
        Peer p = peers.get(idx);
        if (p.appInstanceId.equals(appInstanceId)) return;
        String rowId = p.deviceId.equals(appInstanceId) ? p.deviceId : appInstanceId;
        peers.set(idx, new Peer(rowId, p.host, p.port, appInstanceId, p.peerToken));
    }
}
