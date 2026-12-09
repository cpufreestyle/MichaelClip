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
    private static final String TRUST_PREFS = "michaelclip.trusted";

    private static PairingCode instance;

    /** deviceId of every peer this device has trusted. */
    private final java.util.Set<String> trusted =
            java.util.Collections.synchronizedSet(new java.util.HashSet<String>());

    /** The code currently shown in the UI. Regenerated on demand. */
    private volatile String code;
    private long expiresAt = 0;
    private static final long VALIDITY_MS = 300_000; // 5 minutes
    private int failedAttempts = 0;
    private long lockedUntil = 0;

    private PairingCode() {}

    /**
     * Loads the trust records from disk. They used to live only in memory,
     * so a restart forgot every peer and the automatic token recovery had
     * nothing to authorize against.
     */
    private void loadTrusted(android.content.Context c) {
        if (c == null) return;
        try {
            String raw = c.getSharedPreferences(TRUST_PREFS, android.content.Context.MODE_PRIVATE)
                    .getString("peers", "");
            if (raw == null || raw.isEmpty()) return;
            for (String id : raw.split("\n")) {
                if (!id.isEmpty()) trusted.add(id);
            }
        } catch (Exception e) {
            Log.w(TAG, "could not load trusted peers", e);
        }
    }

    private void saveTrusted(android.content.Context c) {
        if (c == null) return;
        try {
            StringBuilder sb = new StringBuilder();
            synchronized (trusted) {
                for (String id : trusted) {
                    if (sb.length() > 0) sb.append('\n');
                    sb.append(id);
                }
            }
            c.getSharedPreferences(TRUST_PREFS, android.content.Context.MODE_PRIVATE)
                    .edit().putString("peers", sb.toString()).apply();
        } catch (Exception e) {
            Log.w(TAG, "could not save trusted peers", e);
        }
    }

    /** Loads the persisted trust records. Call once the app context exists. */
    public void restore(android.content.Context c) {
        loadTrusted(c);
    }

    public static synchronized PairingCode get() {
        if (instance == null) {
            instance = new PairingCode();
        }
        return instance;
    }

    /** The code this device displays. Stable until rotated or expired. */
    public synchronized String current() {
        long now = System.currentTimeMillis();
        if (code == null || now > expiresAt) {
            rotate();
        }
        return code;
    }

    /** Issue a fresh code, invalidating the previous one. */
    public synchronized String rotate() {
        code = generate();
        expiresAt = System.currentTimeMillis() + VALIDITY_MS;
        failedAttempts = 0;
        lockedUntil = 0;
        return code;
    }

    public static final class VerifyResult {
        public final boolean valid;
        public final String reason;
        public VerifyResult(boolean valid, String reason) {
            this.valid = valid;
            this.reason = reason;
        }
    }

    public synchronized VerifyResult verify(String submitted) {
        long now = System.currentTimeMillis();
        if (now < lockedUntil) {
            long remainSec = (lockedUntil - now + 999) / 1000;
            return new VerifyResult(false, "Too many failed attempts. Locked for " + remainSec + "s");
        }
        if (code == null || now > expiresAt) {
            rotate();
            return new VerifyResult(false, "Pairing code expired");
        }
        if (code.equals(normalize(submitted))) {
            failedAttempts = 0;
            return new VerifyResult(true, null);
        } else {
            failedAttempts++;
            if (failedAttempts >= 5) {
                lockedUntil = now + 30_000; // 30s lock
                rotate();
                return new VerifyResult(false, "Too many failed attempts. Code rotated and locked for 30s");
            }
            return new VerifyResult(false, "Invalid pairing code");
        }
    }

    public boolean isTrusted(String deviceId) {
        return deviceId != null && trusted.contains(deviceId);
    }

    public void grant(String deviceId) {
        if (deviceId != null && !deviceId.isEmpty()) {
            trusted.add(deviceId);
            Log.i(TAG, "trusted " + deviceId);
            saveTrusted(AppContext.get());
        }
    }

    /**
     * Six digits, zero padded. Peers send the code as a JSON number, which
     * drops a leading zero, so a code like 050222 arrived as "50222" and
     * never matched. Normalising here fixes every client at once.
     */
    static String normalize(String submitted) {
        if (submitted == null) return "";
        StringBuilder digits = new StringBuilder();
        for (int i = 0; i < submitted.length(); i++) {
            char c = submitted.charAt(i);
            if (c >= '0' && c <= '9') digits.append(c);
        }
        if (digits.length() == 0) return "";
        if (digits.length() >= CODE_LENGTH) {
            return digits.substring(digits.length() - CODE_LENGTH);
        }
        StringBuilder out = new StringBuilder();
        for (int i = digits.length(); i < CODE_LENGTH; i++) out.append('0');
        out.append(digits);
        return out.toString();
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
