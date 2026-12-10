package com.michaelqiu.clip.core;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONObject;

import java.util.Iterator;
import java.util.UUID;

/**
 * Peer tokens gate the sync routes. Pairing proves the peer read the 6-digit
 * code; the token issued in that exchange is what /sync/paste and
 * /pull/paste require. Tokens persist in SharedPreferences so a paired
 * device keeps working across restarts until it is explicitly unpaired.
 */
public final class PeerTokens {
    private static final String PREFS = "michaelclip.peertokens";

    private PeerTokens() {}

    private static SharedPreferences prefs(Context c) {
        if (c == null) return null;
        try {
            return c.getApplicationContext()
                    .getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        } catch (Exception e) {
            return null;
        }
    }

    /** Issues (or re-issues) the token a peer id must present. */
    public static synchronized String issue(Context c, String peerId) {
        if (peerId == null || peerId.isEmpty()) return "";
        SharedPreferences p = prefs(c);
        if (p == null) return "";
        String token = UUID.randomUUID().toString().replace("-", "");
        p.edit().putString(peerId, token).apply();
        android.util.Log.i("PeerTokens", "issued sync token to " + peerId);
        return token;
    }

    /**
     * The token a peer id must present, issued only if it has none yet.
     *
     * A repeated pairing must not rotate the token: the peer that asks to be
     * trusted is handed the token, but the other side — the device that
     * submitted the pairing code — keeps the token it was given earlier and
     * never learns about the new one. Rotating here invalidated that side's
     * token, and its next push was answered with 403 until the pairing was
     * repeated from the other direction.
     */
    public static synchronized String issueIfNeeded(Context c, String peerId) {
        if (peerId == null || peerId.isEmpty()) return "";
        SharedPreferences p = prefs(c);
        if (p == null) return "";
        String existing = p.getString(peerId, null);
        if (existing != null && !existing.isEmpty()) return existing;
        return issue(c, peerId);
    }

    public static synchronized void revoke(Context c, String peerId) {
        SharedPreferences p = prefs(c);
        if (p == null) return;
        p.edit().remove(peerId).apply();
    }

    /**
     * True when this device already issued a token to that peer. Tokens are
     * only minted after a pairing code has been verified, so this is itself
     * proof of a completed pairing. /sync/token accepts it as an alternative to
     * the trust list: the two are stored separately and have been observed to
     * disagree, and a peer that held a token but was missing from the trust
     * list could then never recover after a storage reset on its own side.
     */
    public static synchronized boolean hasToken(Context c, String peerId) {
        if (peerId == null || peerId.isEmpty()) return false;
        SharedPreferences p = prefs(c);
        if (p == null) return false;
        String expected = p.getString(peerId, null);
        return expected != null && !expected.isEmpty();
    }

    public static synchronized boolean isValid(Context c, String peerId, String token) {
        SharedPreferences p = prefs(c);
        if (p == null) return false;
        String expected = p.getString(peerId, null);
        if (expected == null || expected.isEmpty() || token == null) return false;
        if (token.length() != expected.length()) return false;
        int diff = 0;
        for (int i = 0; i < expected.length(); i++) {
            diff |= expected.charAt(i) ^ token.charAt(i);
        }
        return diff == 0;
    }
}
