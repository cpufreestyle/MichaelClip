package com.michaelqiu.clip.core;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.os.Build;
import android.os.IBinder;

/**
 * Foreground service that owns the sync server and mDNS advertisement, so both
 * survive the Activity going to the background. Mirrors how the desktop app
 * runs its ktor server and JmDNS as process-level singletons rather than as
 * window-scoped components.
 */
public final class SyncService extends Service {
    private static final String CHANNEL = "michaelclip.sync";
    private static final int NOTIFICATION_ID = 1001;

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
        if (Build.VERSION.SDK_INT >= 34) {
            startForeground(NOTIFICATION_ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC);
        } else {
            startForeground(NOTIFICATION_ID, n);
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
}
