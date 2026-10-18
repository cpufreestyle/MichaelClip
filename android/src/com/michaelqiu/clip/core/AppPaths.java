package com.michaelqiu.clip.core;

import android.content.Context;

import java.io.File;

/** Paths under the app-private data dir, mirrors the macOS AppPaths. */
public final class AppPaths {
    private AppPaths() {}

    private static File root() {
        return AppContext.get().getFilesDir().getParentFile();
    }

    public static File userData() { return root(); }
    public static File data() { return new File(root(), "data"); }
    public static File images() { return new File(root(), "images"); }
    public static File icons() { return new File(root(), "icons"); }
    public static File files() { return new File(root(), "files"); }
    public static File temp() { return new File(root(), "temp"); }
    public static File logs() { return new File(root(), "logs"); }
    public static File opengraph() { return new File(root(), "opengraph"); }
    public static File encrypt() { return new File(root(), "encrypt"); }
    public static File configFile() { return new File(root(), "appConfig.json"); }

    public static void ensureAllExist() {
        File[] dirs = {data(), images(), icons(), files(), temp(), logs(), opengraph(), encrypt()};
        for (File d : dirs) {
            if (!d.exists()) d.mkdirs();
        }
    }
}
