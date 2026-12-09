package com.michaelqiu.clip.core;

import android.app.Application;
import android.content.Context;

/**
 * Process-wide context holder.
 *
 * get() returns null before onCreate runs. That happens for real: the
 * foreground service or a broadcast can reach core code in a fresh process
 * ahead of the Application callback. Callers therefore have to treat the
 * result as nullable; handing back an unattached Application instead made
 * getSharedPreferences throw NullPointerException from its internal
 * mBase field, which killed the app on launch.
 */
public final class AppContext extends Application {
    private static volatile AppContext instance;

    @Override
    public void onCreate() {
        super.onCreate();
        instance = this;
        // The trust records used to live only in memory, so a restart forgot
        // every peer and the automatic token recovery had nothing to check
        // against.
        PairingCode.get().restore(this);
    }

    /** The application context, or null before onCreate has run. */
    public static Context get() {
        return instance;
    }
}
