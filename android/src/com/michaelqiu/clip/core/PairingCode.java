package com.michaelqiu.clip.core;

import android.util.Log;

import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;

/**
 * The 6-digit pairing code this device shows, and the trust records it grants.
 *
 * Each side owns a code. A peer pairs by POSTing /sync/trust with the code it
 * read off the other device, so the exchange is mutually confirming: you can
 * only pair if you can see the code the other device is displaying.
 *
 * Wire format matches com.crosspaste.dto.secure.TrustRequest.
 */
public final class PairingCode {
    private static final String TAG = "PairingCode";
    private static final int CODE_LENGTH = 6;

    private static PairingCode instance;

    /** deviceId of every peer this device has trusted. */
    private final java.util.Set<String> trusted =
            java.util.Collections.synchronizedSet(new java.util.HashSet<String>());

    /** The code currently shown in the UI. Regenerated on demand. */
    private volatile String code;

    private PairingCode() {}

    public static synchronized PairingCode get() {
        if (instance == null) {
            instance = new PairingCode();
        }
        return instance;
    }

    /** The code this device displays. Stable until rotated. */
    public String current() {
        if (code == null) {
            code = generate();
        }
        return code;
    }

    /** Issue a fresh code, invalidating the previous one. */
    public String rotate() {
        code = generate();
        return code;
    }

    public boolean isTrusted(String deviceId) {
        return deviceId != null && trusted.contains(deviceId);
    }

    public void grant(String deviceId) {
        if (deviceId != null && !deviceId.isEmpty()) {
            trusted.add(deviceId);
            Log.i(TAG, "trusted " + deviceId);
        }
    }

    private static String generate() {
        StringBuilder b = new StringBuilder(CODE_LENGTH);
        // A 6-digit code has 10^6 values, plenty for a code that lives minutes.
        SecureRandom r = new SecureRandom();
        for (int i = 0; i < CODE_LENGTH; i++) {
            b.append((char) ('0' + r.nextInt(10)));
        }
        return b.toString();
    }
}