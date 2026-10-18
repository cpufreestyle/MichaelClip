package com.michaelqiu.clip.core;

import android.app.Application;
import android.content.Context;

/** Process-wide context holder. */
public final class AppContext extends Application {
    private static Context ctx;

    @Override
    public void onCreate() {
        super.onCreate();
        ctx = getApplicationContext();
    }

    public static Context get() {
        return ctx;
    }
}
