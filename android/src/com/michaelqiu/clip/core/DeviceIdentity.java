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

    private DeviceIdentity() {}

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    /** Upper-cased UUID, matching DesktopDeviceUtils.createAppInstanceId(). */
    public static String appInstanceId() {
        Context c = AppContext.get();
        SharedPreferences p = prefs(c);
        String v = p.getString(KEY_INSTANCE, null);
        if (v == null) {
            v = UUID.randomUUID().toString().toUpperCase();
            p.edit().putString(KEY_INSTANCE, v).apply();
        }
        return v;
    }

    public static String deviceId() {
        Context c = AppContext.get();
        SharedPreferences p = prefs(c);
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
