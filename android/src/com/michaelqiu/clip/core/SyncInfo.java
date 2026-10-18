package com.michaelqiu.clip.core;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.List;

/**
 * SyncInfo / AppInfo / EndpointInfo / HostInfo, mirrors
 * com.crosspaste.dto.sync.* so the wire shape matches the desktop app.
 */
public final class SyncInfo {
    public final String appInstanceId;
    public final String appVersion;
    public final String appRevision;
    public final String userName;
    public final int pairingVersion;
    public final String deviceId;
    public final String deviceName;
    public final String platformName;
    public final String platformArch;
    public final int platformBitMode;
    public final String platformVersion;
    public final JSONArray hostInfoList;
    public final int port;

    private SyncInfo(int port) {
        this.appInstanceId = DeviceIdentity.appInstanceId();
        this.appVersion = "2.2.0";
        this.appRevision = "2544";
        this.userName = android.os.Build.USER;
        this.pairingVersion = 3;
        this.deviceId = DeviceIdentity.deviceId();
        this.deviceName = DeviceIdentity.deviceName();
        this.platformName = "Android";
        this.platformArch = android.os.Build.SUPPORTED_ABIS.length > 0
                ? android.os.Build.SUPPORTED_ABIS[0] : "arm64-v8a";
        this.platformBitMode = 64;
        this.platformVersion = String.valueOf(android.os.Build.VERSION.RELEASE);
        this.port = port;
        this.hostInfoList = new JSONArray();
        List<String> addrs = SyncServer.localAddresses();
        for (String a : addrs) {
            try {
                JSONObject h = new JSONObject();
                h.put("networkPrefixLength", 24);
                h.put("hostAddress", a);
                h.put("lastSeen", 0);
                hostInfoList.put(h);
            } catch (Exception ignored) {}
        }
    }

    public static SyncInfo local(int port) {
        return new SyncInfo(port);
    }

    @Override
    public String toString() {
        JSONObject o = new JSONObject();
        try {
            JSONObject app = new JSONObject();
            app.put("appInstanceId", appInstanceId);
            app.put("appVersion", appVersion);
            app.put("appRevision", appRevision);
            app.put("userName", userName);
            app.put("pairingVersion", pairingVersion);
            JSONObject platform = new JSONObject();
            platform.put("name", platformName);
            platform.put("arch", platformArch);
            platform.put("bitMode", platformBitMode);
            platform.put("version", platformVersion);
            JSONObject endpoint = new JSONObject();
            endpoint.put("deviceId", deviceId);
            endpoint.put("deviceName", deviceName);
            endpoint.put("platform", platform);
            endpoint.put("hostInfoList", hostInfoList);
            endpoint.put("port", port);
            o.put("appInfo", app);
            o.put("endpointInfo", endpoint);
        } catch (Exception ignored) {}
        return o.toString();
    }
}
