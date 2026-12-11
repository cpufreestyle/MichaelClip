package com.michaelqiu.clip.core;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.os.Build;
import android.os.IBinder;
import android.util.Log;

import java.util.List;

/**
 * Foreground service that owns the sync server and mDNS advertisement, so both
 * survive the Activity going to the background. Mirrors how the desktop app
 * runs its ktor server and JmDNS as process-level singletons rather than as
 * window-scoped components.
 */
public final class SyncService extends Service {
    private static final String TAG = "SyncService";
    private static final String CHANNEL = "michaelclip.sync";
    private static final int NOTIFICATION_ID = 1001;

    /**
     * Keeps remembered peers pointed at the address they are using right now.
     * Address refresh used to run only while the devices screen was open, so a
     * Mac that changed IP left the stored row stale and every push failed with
     * a connection error until the user re-paired. The service outlives the
     * Activity, so it owns this instead.
     */
    private BonjourDiscovery addressRefresh;

    @Override
    public void onCreate() {
        super.onCreate();
        createChannel();
        Notification n = new Notification.Builder(this, CHANNEL)
                .setContentTitle(getString(com.michaelqiu.clip.R.string.app_name))
                .setContentText(getString(com.michaelqiu.clip.R.string.listening_on) + " "
                        + com.michaelqiu.clip.core.SyncServer.get().port())
                .setSmallIcon(com.michaelqiu.clip.R.drawable.ic_launcher_foreground)
                .setOngoing(true)
                .build();
        try {
            if (Build.VERSION.SDK_INT >= 34) {
                startForeground(NOTIFICATION_ID, n,
                        ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE);
            } else {
                startForeground(NOTIFICATION_ID, n);
            }
        } catch (Exception e) {
            // The sync server itself is a process-level singleton started by
            // MainActivity, so losing the foreground wrapper only limits
            // background lifetime. Stopping here is required: a service
            // started with startForegroundService() must either call
            // startForeground() or stop itself, otherwise the system kills
            // the app with ForegroundServiceDidNotStopInTimeException.
            Log.w(TAG, "foreground start denied, stopping service", e);
            stopSelf();
            return;
        }
        startAddressRefresh();
    }

    @Override
    public void onTimeout(int startId) {
        // No timeout applies to connectedDevice, but honor any future one by
        // shutting down instead of letting the system kill the process.
        Log.w(TAG, "foreground service timeout, stopping");
        stopSelf();
    }

    private void startAddressRefresh() {
        if (addressRefresh != null) return;
        addressRefresh = new BonjourDiscovery(this, new BonjourDiscovery.Listener() {
            @Override
            public void onDevicesChanged(
                    List<BonjourDiscovery.DiscoveredDevice> list) {
                for (BonjourDiscovery.DiscoveredDevice d : list) {
                    if (d.deviceId == null || d.deviceId.isEmpty()) continue;
                    // No-op when the row already points here, so the periodic
                    // re-announce does not rewrite preferences.
                    KnownPeers.updateAddress(SyncService.this, d.deviceId,
                            d.host, d.port, d.appInstanceId);
                }
            }
        });
        try {
            addressRefresh.start();
        } catch (Exception e) {
            Log.w("SyncService", "address refresh unavailable", e);
        }
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        // The server itself is started by MainActivity before this service is
        // bound; here we only make sure it stays alive.
        return START_STICKY;
    }

    private void createChannel() {
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        if (nm == null) return;
        NotificationChannel ch = new NotificationChannel(CHANNEL,
                getString(com.michaelqiu.clip.R.string.app_name),
                NotificationManager.IMPORTANCE_LOW);
        ch.setShowBadge(false);
        nm.createNotificationChannel(ch);
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }

    @Override
    public void onDestroy() {
        if (addressRefresh != null) {
            addressRefresh.stop();
            addressRefresh = null;
        }
        super.onDestroy();
    }
}
