package com.michaelqiu.clip.core;

import android.content.Context;

import java.io.File;

/**
 * Paths under the app-private data dir, mirrors the macOS AppPaths.
 *
 * Every accessor returns null before Application.onCreate has run. Core code
 * treats that as "no storage yet" instead of crashing: a foreground service
 * or broadcast can reach this class in a fresh process ahead of onCreate,
 * and a NullPointerException there killed the app on launch.
 */
public final class AppPaths {
    private AppPaths() {}

    private static File root() {
        Context c = AppContext.get();
        if (c == null) return null;
        try {
            return c.getFilesDir().getParentFile();
        } catch (Exception e) {
            return null;
        }
    }

    private static File child(String name) {
        File r = root();
        return r == null ? null : new File(r, name);
    }

    public static File userData() { return root(); }
    public static File data() { return child("data"); }
    public static File images() { return child("images"); }
    public static File icons() { return child("icons"); }
    public static File files() { return child("files"); }
    public static File temp() { return child("temp"); }
    public static File logs() { return child("logs"); }
    public static File opengraph() { return child("opengraph"); }
    public static File encrypt() { return child("encrypt"); }
    public static File configFile() { return child("appConfig.json"); }

    public static void ensureAllExist() {
        File[] dirs = {data(), images(), icons(), files(), temp(), logs(), opengraph(), encrypt()};
        for (File d : dirs) {
            if (d == null) continue;
            if (!d.exists()) d.mkdirs();
        }
    }
}
