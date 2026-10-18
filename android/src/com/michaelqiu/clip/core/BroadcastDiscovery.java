package com.michaelqiu.clip.core;

import android.content.Context;
import android.net.wifi.WifiManager;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;

import org.json.JSONObject;

import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.Inet4Address;
import java.net.InterfaceAddress;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Enumeration;
import java.util.List;
import java.util.concurrent.ConcurrentHashMap;

/**
 * UDP broadcast fallback for device discovery.
 *
 * NsdManager depends on the system mDNS daemon (mdnsd). Some OEM builds -
 * notably Xiaomi's HyperOS - leave that daemon dead, so discovery starts
 * without error but never reports a peer. This class bypasses the system
 * service entirely and speaks to other MichaelClip instances directly over
 * subnet-directed broadcast.
 *
 * Both sides must have this enabled: a probe is answered only by another
 * instance running a listener. mDNS remains the primary path, so this is
 * only additive when the system path yields nothing.
 */
public final class BroadcastDiscovery {
    private static final String TAG = "BroadcastDiscovery";
    public static final int PROBE_PORT = 13129;
    private static final String PROBE_MAGIC = "MICHAELCLIP-DISCOVER-V1";
    private static final int PROBE_INTERVAL_MS = 5000;

    public interface Listener {
        void onBroadcastDevicesChanged(List<DiscoveredDevice> devices);
    }

    /** Same shape as BonjourDiscovery.DiscoveredDevice so callers can merge them. */
    public static final class DiscoveredDevice {
        public final String deviceId;
        public final String deviceName;
        public final String platformName;
        public final String platformArch;
        public final String platformVersion;
        public final String host;
        public final int port;
        public final String appInstanceId;

        DiscoveredDevice(String deviceId, String deviceName, String platformName,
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
    }

    private final Context app;
    private final Listener listener;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ConcurrentHashMap<String, DiscoveredDevice> found =
            new ConcurrentHashMap<String, DiscoveredDevice>();

    private WifiManager.MulticastLock lock;
    private DatagramSocket socket;
    private Thread receiver;
    private Thread prober;
    private volatile boolean running;

    public BroadcastDiscovery(Context c, Listener l) {
        this.app = c.getApplicationContext();
        this.listener = l;
    }

    public void start() {
        if (running) return;
        running = true;
        acquireMulticastLock();
        openSocket();
        startReceiver();
        startProber();
        Log.i(TAG, "broadcast discovery started on " + PROBE_PORT);
    }

    public void stop() {
        running = false;
        if (socket != null) {
            socket.close();
            socket = null;
        }
        releaseMulticastLock();
        found.clear();
        publish();
    }

    private void acquireMulticastLock() {
        try {
            WifiManager wm = (WifiManager) app.getSystemService(Context.WIFI_SERVICE);
            if (wm == null) return;
            lock = wm.createMulticastLock("michaelclip.broadcast");
            lock.setReferenceCounted(false);
            lock.acquire();
        } catch (Exception e) {
            Log.w(TAG, "multicast lock failed", e);
        }
    }

    private void releaseMulticastLock() {
        if (lock == null) return;
        try {
            if (lock.isHeld()) lock.release();
        } catch (Exception ignored) {}
        lock = null;
    }

    private void openSocket() {
        try {
            socket = new DatagramSocket(null);
            socket.setReuseAddress(true);
            socket.setBroadcast(true);
            socket.bind(new java.net.InetSocketAddress(PROBE_PORT));
        } catch (IOException e) {
            Log.w(TAG, "cannot bind " + PROBE_PORT + ", falling back to ephemeral", e);
            try {
                socket = new DatagramSocket();
                socket.setBroadcast(true);
            } catch (IOException e2) {
                Log.e(TAG, "no udp socket available", e2);
            }
        }
    }

    private void startReceiver() {
        if (socket == null) return;
        receiver = new Thread(new Runnable() {
            @Override
            public void run() {
                byte[] buf = new byte[2048];
                while (running) {
                    try {
                        DatagramPacket p = new DatagramPacket(buf, buf.length);
                        socket.receive(p);
                        handlePacket(p);
                    } catch (IOException e) {
                        if (running) Log.w(TAG, "receive failed", e);
                        return;
                    }
                }
            }
        }, "bc-recv");
        receiver.setDaemon(true);
        receiver.start();
    }

    private void startProber() {
        prober = new Thread(new Runnable() {
            @Override
            public void run() {
                while (running) {
                    sendProbe();
                    try {
                        Thread.sleep(PROBE_INTERVAL_MS);
                    } catch (InterruptedException e) {
                        return;
                    }
                }
            }
        }, "bc-probe");
        prober.setDaemon(true);
        prober.start();
    }

    private void sendProbe() {
        if (socket == null) return;
        byte[] payload = (PROBE_MAGIC + "|" + DeviceIdentity.deviceName())
                .getBytes(StandardCharsets.UTF_8);
        for (String target : broadcastTargets()) {
            try {
                socket.send(new DatagramPacket(payload, payload.length,
                        InetAddress.getByName(target), PROBE_PORT));
            } catch (IOException ignored) {
                // A dead target (no host on that subnet) is expected.
            }
        }
    }

    /** Subnet-directed broadcast addresses, plus the global broadcast. */
    private List<String> broadcastTargets() {
        List<String> out = new ArrayList<String>();
        try {
            for (Enumeration<NetworkInterface> en = NetworkInterface.getNetworkInterfaces();
                 en.hasMoreElements(); ) {
                NetworkInterface nif = en.nextElement();
                if (!nif.isUp() || nif.isLoopback()) continue;
                for (Enumeration<InetAddress> ea = nif.getInetAddresses(); ea.hasMoreElements(); ) {
                    InetAddress addr = ea.nextElement();
                    if (!(addr instanceof Inet4Address)) continue;
                    for (InterfaceAddress ia : nif.getInterfaceAddresses()) {
                        if (ia.getAddress().equals(addr)) {
                            InetAddress b = ia.getBroadcast();
                            if (b != null) out.add(b.getHostAddress());
                        }
                    }
                }
            }
        } catch (Exception e) {
            Log.w(TAG, "enumerate interfaces failed", e);
        }
        if (!out.contains("255.255.255.255")) out.add("255.255.255.255");
        return out;
    }

    private void handlePacket(DatagramPacket p) {
        try {
            String msg = new String(p.getData(), p.getOffset(), p.getLength(), StandardCharsets.UTF_8);
            if (!msg.startsWith(PROBE_MAGIC)) return;
            String[] parts = msg.split("\\|", 2);
            if (parts.length < 2) return;
            String peerName = parts[1];
            if (peerName.equals(DeviceIdentity.deviceName())) return;

            String host = p.getAddress().getHostAddress();
            // Answer the probe so the peer learns about us too. Discovery is
            // mutual: both sides list each other after one exchange.
            sendAnswer(host);

            DiscoveredDevice d = new DiscoveredDevice(
                    peerName, peerName, "Desktop", "", "", host, PROBE_PORT, peerName);
            found.put(peerName, d);
            publish();
            Log.i(TAG, "found peer " + peerName + " at " + host);
        } catch (Exception e) {
            Log.w(TAG, "bad probe packet", e);
        }
    }

    private void sendAnswer(String host) {
        if (socket == null) return;
        try {
            byte[] payload = (PROBE_MAGIC + "|" + DeviceIdentity.deviceName())
                    .getBytes(StandardCharsets.UTF_8);
            socket.send(new DatagramPacket(payload, payload.length,
                    InetAddress.getByName(host), PROBE_PORT));
        } catch (IOException ignored) {}
    }

    private void publish() {
        main.post(new Runnable() {
            @Override
            public void run() {
                List<DiscoveredDevice> copy = new ArrayList<DiscoveredDevice>();
                Collections.addAll(copy, found.values().toArray(new DiscoveredDevice[0]));
                listener.onBroadcastDevicesChanged(copy);
            }
        });
    }
}
