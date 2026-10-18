package com.michaelqiu.clip.core;

import android.app.Service;
import android.content.Intent;
import android.net.nsd.NsdManager;
import android.net.nsd.NsdServiceInfo;
import android.os.Build;
import android.os.IBinder;
import android.util.Log;

/**
 * mDNS advertisement, mirrors com.crosspaste.net.DesktopPasteBonjourService.
 * Registers _crosspasteService._tcp with the SyncInfo JSON Base64-encoded and
 * chunked across TXT records, the same service type the desktop app browses.
 */
public final class BonjourService extends Service {
    private static final String TAG = "BonjourService";
    private static final String SERVICE_TYPE = "_crosspasteService._tcp";
    private static final int CHUNK = 200;

    private NsdManager nsd;
    private NsdManager.RegistrationListener listener;

    @Override
    public void onCreate() {
        super.onCreate();
        nsd = (NsdManager) getSystemService(NSD_SERVICE);
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        start();
        return START_STICKY;
    }

    private void start() {
        stop();
        int port = SyncServer.get().port();
        if (port == 0) return;

        String b64 = android.util.Base64.encodeToString(
                SyncInfo.local(port).toString().getBytes(java.nio.charset.StandardCharsets.UTF_8),
                android.util.Base64.NO_WRAP);

        int count = (b64.length() + CHUNK - 1) / CHUNK;
        NsdServiceInfo info = new NsdServiceInfo();
        info.setServiceName(DeviceIdentity.deviceName());
        info.setServiceType(SERVICE_TYPE);
        info.setPort(port);
        // TXT records are capped at 255 bytes; split the payload into chunks.
        for (int i = 0; i < count; i++) {
            int end = Math.min(b64.length(), (i + 1) * CHUNK);
            info.setAttribute("chunk" + i, b64.substring(i * CHUNK, end));
        }
        info.setAttribute("chunkCount", String.valueOf(count));

        listener = new NsdManager.RegistrationListener() {
            @Override
            public void onRegistrationFailed(NsdServiceInfo serviceInfo, int errorCode) {
                Log.w(TAG, "registration failed: " + errorCode);
            }

            @Override
            public void onUnregistrationFailed(NsdServiceInfo serviceInfo, int errorCode) {
                Log.w(TAG, "unregistration failed: " + errorCode);
            }

            @Override
            public void onServiceRegistered(NsdServiceInfo serviceInfo) {
                Log.i(TAG, "registered " + serviceInfo.getServiceName() + " on " + serviceInfo.getPort());
            }

            @Override
            public void onServiceUnregistered(NsdServiceInfo serviceInfo) {
                Log.i(TAG, "unregistered");
            }
        };
        nsd.registerService(info, NsdManager.PROTOCOL_DNS_SD, listener);
    }

    private void stop() {
        if (listener != null) {
            try {
                nsd.unregisterService(listener);
            } catch (Exception ignored) {}
            listener = null;
        }
    }

    @Override
    public void onDestroy() {
        stop();
        super.onDestroy();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }
}
