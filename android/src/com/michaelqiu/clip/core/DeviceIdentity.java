package com.michaelqiu.clip.core;

import android.content.Context;
import android.content.SharedPreferences;

import java.util.UUID;

/**
 * Device identity, mirrors com.crosspaste.utils.DesktopDeviceUtils.
 */
public final class DeviceIdentity {
    private static final String PREFS = "michaelclip.identity";
    private static final String KEY_INSTANCE = "appInstanceId";
    private static final String KEY_DEVICE = "deviceId";

    private static volatile String fallbackInstance;
    private static volatile String fallbackDevice;

    private DeviceIdentity() {}

    private static SharedPreferences prefs(Context c) {
        if (c == null) return null;
        try {
            return c.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        } catch (Exception e) {
            return null;
        }
    }

    /** Upper-cased UUID, matching DesktopDeviceUtils.createAppInstanceId(). */
    public static String appInstanceId() {
        SharedPreferences p = prefs(AppContext.get());
        if (p == null) {
            // No storage yet. Hand back a stable-for-this-process id rather
            // than throwing: identity is used on every outgoing request, and
            // an NPE here killed the app during startup.
            if (fallbackInstance == null) {
                fallbackInstance = UUID.randomUUID().toString().toUpperCase();
            }
            return fallbackInstance;
        }
        String v = p.getString(KEY_INSTANCE, null);
        if (v == null) {
            v = UUID.randomUUID().toString().toUpperCase();
            p.edit().putString(KEY_INSTANCE, v).apply();
        }
        return v;
    }

    public static String deviceId() {
        SharedPreferences p = prefs(AppContext.get());
        if (p == null) {
            if (fallbackDevice == null) {
                fallbackDevice = UUID.randomUUID().toString();
            }
            return fallbackDevice;
        }
        String v = p.getString(KEY_DEVICE, null);
        if (v == null) {
            v = UUID.randomUUID().toString();
            p.edit().putString(KEY_DEVICE, v).apply();
        }
        return v;
    }

    public static String deviceName() {
        return android.os.Build.MODEL;
    }
}
