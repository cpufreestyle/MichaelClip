public final class Peer {
    public final String deviceId;
    public final String host;
    public final int port;
    public final String appInstanceId;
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
}
