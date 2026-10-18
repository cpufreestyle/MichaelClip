package com.michaelqiu.clip.core;

import android.content.Context;
import android.net.wifi.WifiManager;
import android.net.nsd.NsdManager;
import android.net.nsd.NsdServiceInfo;
import android.os.Handler;
import android.os.Looper;
import android.util.Base64;
import android.util.Log;

import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/**
 * mDNS discovery, mirrors com.crosspaste.net.DesktopServiceListener.
 * Browses _crosspasteService._tcp, the same service type the desktop app
 * advertises, and decodes the SyncInfo JSON out of the chunked TXT records.
 */
public final class BonjourDiscovery {
    private static final String TAG = "BonjourDiscovery";
    private static final String SERVICE_TYPE = "_crosspasteService._tcp";
    private static final int CHUNK = 200;

    public interface Listener {
        void onDevicesChanged(List<DiscoveredDevice> devices);
    }

    public static final class DiscoveredDevice {
        public final String deviceId;
        public final String deviceName;
        public final String platformName;
        public final String platformArch;
        public final String platformVersion;
        public final String host;
        public final int port;
        public final String appInstanceId;

        public DiscoveredDevice(String deviceId, String deviceName, String platformName,
                                String platformArch, String platformVersion,
                                String host, int port, String appInstanceId) {
            this.deviceId = deviceId;
            this.deviceName = deviceName;
            this.platformName = platformName;
            this.platformArch = platformArch;
            this.platformVersion = platformVersion;
            this.host = host;
            this.port = port;
            this.appInstanceId = appInstanceId;
        }

        /** Adapter over the broadcast fallback's device shape. */
        public static DiscoveredDevice from(BroadcastDiscovery.DiscoveredDevice b) {
            return new DiscoveredDevice(b.deviceId, b.deviceName, b.platformName,
                    b.platformArch, b.platformVersion, b.host, b.port, b.appInstanceId);
        }
    }

    private final NsdManager nsd;
    private final WifiManager wifi;
    private WifiManager.MulticastLock multicastLock;
    private final Listener listener;
    private final List<DiscoveredDevice> devices = new ArrayList<DiscoveredDevice>();
    private final Handler main = new Handler(Looper.getMainLooper());

    private NsdManager.DiscoveryListener discoveryListener;
    private final List<PendingResolve> pending = new ArrayList<PendingResolve>();

    private static final class PendingResolve {
        final NsdServiceInfo info;
        PendingResolve(NsdServiceInfo info) { this.info = info; }
    }

    public BonjourDiscovery(Context c, Listener l) {
        this.nsd = (NsdManager) c.getSystemService(Context.NSD_SERVICE);
        this.wifi = (WifiManager) c.getApplicationContext()
                .getSystemService(Context.WIFI_SERVICE);
        this.listener = l;
    }

    public void start() {
        acquireMulticastLock();
        // Only tear down the listener, not the cached list: onServiceFound
        // re-announces every peer shortly after discovery starts.
        teardownListener();
        discoveryListener = new NsdManager.DiscoveryListener() {
            @Override
            public void onDiscoveryStarted(String regType) {
                Log.i(TAG, "discovery started");
            }

            @Override
            public void onDiscoveryStopped(String serviceType) {
                Log.i(TAG, "discovery stopped");
            }

            @Override
            public void onStartDiscoveryFailed(String serviceType, int errorCode) {
                Log.w(TAG, "start discovery failed: " + errorCode);
            }

            @Override
            public void onStopDiscoveryFailed(String serviceType, int errorCode) {
                Log.w(TAG, "stop discovery failed: " + errorCode);
            }

            @Override
            public void onServiceLost(NsdServiceInfo serviceInfo) {
                String name = serviceInfo.getServiceName();
                synchronized (devices) {
                    for (int i = devices.size() - 1; i >= 0; i--) {
                        if (devices.get(i).deviceName.equals(name)) {
                            devices.remove(i);
                        }
                    }
                }
                publish();
            }

            @Override
            public void onServiceFound(NsdServiceInfo serviceInfo) {
                // Skip our own advertisement.
                if (serviceInfo.getServiceName().equals(DeviceIdentity.deviceName())) {
                    return;
                }
                synchronized (pending) {
                    pending.add(new PendingResolve(serviceInfo));
                }
                nsd.resolveService(serviceInfo, new NsdManager.ResolveListener() {
                    @Override
                    public void onResolveFailed(NsdServiceInfo info, int errorCode) {
                        Log.w(TAG, "resolve failed: " + errorCode);
                    }

                    @Override
                    public void onServiceResolved(NsdServiceInfo info) {
                        handleResolved(info);
                    }
                });
            }
        };
        nsd.discoverServices(SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, discoveryListener);
    }

    public void stop() {
        teardownListener();
        releaseMulticastLock();
        synchronized (devices) { devices.clear(); }
        synchronized (pending) { pending.clear(); }
        publish();
    }

    /** Devices discovery currently knows about, without waiting for a change. */
    public List<DiscoveredDevice> current() {
        List<DiscoveredDevice> copy = new ArrayList<DiscoveredDevice>();
        synchronized (devices) { copy.addAll(devices); }
        return copy;
    }

    /**
     * NsdManager browsing needs to receive multicast traffic, and the Wi-Fi
     * stack drops multicast packets by default to save power. Without this
     * lock discovery starts but never reports any peer.
     */
    private void acquireMulticastLock() {
        if (wifi == null || (multicastLock != null && multicastLock.isHeld())) return;
        try {
            multicastLock = wifi.createMulticastLock("michaelclip.discovery");
            multicastLock.setReferenceCounted(true);
            multicastLock.acquire();
            Log.i(TAG, "multicast lock acquired");
        } catch (Exception e) {
            Log.w(TAG, "multicast lock failed", e);
        }
    }

    private void releaseMulticastLock() {
        if (multicastLock == null) return;
        try {
            if (multicastLock.isHeld()) multicastLock.release();
        } catch (Exception ignored) {
        }
        multicastLock = null;
    }

    private void teardownListener() {
        if (discoveryListener != null) {
            try {
                nsd.stopServiceDiscovery(discoveryListener);
            } catch (Exception ignored) {}
            discoveryListener = null;
        }
        synchronized (pending) { pending.clear(); }
    }

    private void handleResolved(NsdServiceInfo info) {
        try {
            java.util.Map<String, byte[]> attrs = info.getAttributes();
            byte[] countBytes = attrs.get("chunkCount");
            if (countBytes == null) return;
            int count = Integer.parseInt(new String(countBytes, "UTF-8"));

            StringBuilder b64 = new StringBuilder();
            for (int i = 0; i < count; i++) {
                byte[] chunk = attrs.get("chunk" + i);
                if (chunk == null) return;
                b64.append(new String(chunk, "UTF-8"));
            }
            byte[] raw = Base64.decode(b64.toString(), Base64.DEFAULT);
            JSONObject o = new JSONObject(new String(raw, "UTF-8"));
            JSONObject app = o.getJSONObject("appInfo");
            JSONObject endpoint = o.getJSONObject("endpointInfo");
            JSONObject platform = endpoint.getJSONObject("platform");

            DiscoveredDevice d = new DiscoveredDevice(
                    endpoint.getString("deviceId"),
                    endpoint.getString("deviceName"),
                    platform.getString("name"),
                    platform.getString("arch"),
                    platform.getString("version"),
                    info.getHost().getHostAddress(),
                    info.getPort(),
                    app.getString("appInstanceId"));

            synchronized (devices) {
                boolean found = false;
                for (int i = 0; i < devices.size(); i++) {
                    if (devices.get(i).deviceId.equals(d.deviceId)) {
                        devices.set(i, d);
                        found = true;
                        break;
                    }
                }
                if (!found) devices.add(d);
            }
            publish();
        } catch (Exception e) {
            Log.w(TAG, "failed to decode TXT record", e);
        }
    }

    private void publish() {
        main.post(new Runnable() {
            @Override
            public void run() {
                List<DiscoveredDevice> copy = new ArrayList<DiscoveredDevice>();
                synchronized (devices) { copy.addAll(devices); }
                listener.onDevicesChanged(copy);
            }
        });
    }
}
