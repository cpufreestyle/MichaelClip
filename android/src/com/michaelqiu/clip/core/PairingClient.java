package com.michaelqiu.clip.core;

import android.util.Log;

import org.json.JSONObject;

import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.Signature;
import java.security.interfaces.ECPublicKey;
import java.security.spec.ECGenParameterSpec;

/**
 * Pairing client, mirrors com.crosspaste.net.clientapi.SyncClientApi.trust.
 *
 * Wire format matches com.crosspaste.dto.secure.TrustRequest:
 *   pairingRequest = { signPublicKey, cryptPublicKey, token, timestamp }
 *   signature      = ECDSA/P-256/SHA-256 over
 *                    base64(signPublicKey) + base64(cryptPublicKey) + token + timestamp
 */
public final class PairingClient {
    private static final String TAG = "PairingClient";

    private static PairingClient instance;
    private KeyPair signKey;
    private KeyPair cryptKey;

    private PairingClient() {
        try {
            KeyPairGenerator g = KeyPairGenerator.getInstance("EC");
            g.initialize(new ECGenParameterSpec("secp256r1"));
            signKey = g.generateKeyPair();
            cryptKey = g.generateKeyPair();
        } catch (Exception e) {
            Log.e(TAG, "key generation failed", e);
        }
    }

    public static synchronized PairingClient get() {
        if (instance == null) {
            instance = new PairingClient();
        }
        return instance;
    }

    public String signPublicKeyBase64() {
        return android.util.Base64.encodeToString(
                signKey.getPublic().getEncoded(), android.util.Base64.NO_WRAP);
    }

    /**
     * POST /sync/trust. The token is the 6-digit code shown in the peer's UI.
     * Returns the raw response body, or null on transport failure.
     */
    public String trust(String host, int port, String token) {
        try {
            int tokenInt = Integer.parseInt(token.trim());
            long timestamp = System.currentTimeMillis();

            String canonical = signPublicKeyBase64()
                    + android.util.Base64.encodeToString(
                            cryptKey.getPublic().getEncoded(), android.util.Base64.NO_WRAP)
                    + tokenInt
                    + timestamp;

            Signature sig = Signature.getInstance("SHA256withECDSA");
            sig.initSign(signKey.getPrivate());
            sig.update(canonical.getBytes(StandardCharsets.UTF_8));
            byte[] signature = sig.sign();

            JSONObject pairing = new JSONObject();
            pairing.put("signPublicKey", signPublicKeyBase64());
            pairing.put("cryptPublicKey",
                    android.util.Base64.encodeToString(
                            cryptKey.getPublic().getEncoded(), android.util.Base64.NO_WRAP));
            pairing.put("token", tokenInt);
            pairing.put("timestamp", timestamp);

            JSONObject body = new JSONObject();
            body.put("pairingRequest", pairing);
            body.put("signature",
                    android.util.Base64.encodeToString(signature, android.util.Base64.NO_WRAP));

            byte[] payload = body.toString().getBytes(StandardCharsets.UTF_8);
            URL url = new URL("http://" + host + ":" + port + "/sync/trust");
            HttpURLConnection conn = (HttpURLConnection) url.openConnection();
            conn.setRequestMethod("POST");
            conn.setDoOutput(true);
            conn.setConnectTimeout(5000);
            conn.setReadTimeout(5000);
            conn.setRequestProperty("Content-Type", "application/json");
            // The peer rejects unknown clients with NOT_FOUND_APP_INSTANCE_ID.
            conn.setRequestProperty("appInstanceId", DeviceIdentity.appInstanceId());
            conn.setFixedLengthStreamingMode(payload.length);
            OutputStream os = conn.getOutputStream();
            os.write(payload);
            os.flush();
            os.close();

            int code = conn.getResponseCode();
            java.io.InputStream is = code >= 400 ? conn.getErrorStream() : conn.getInputStream();
            byte[] buf = new byte[4096];
            java.io.ByteArrayOutputStream out = new java.io.ByteArrayOutputStream();
            int n;
            while ((n = is.read(buf)) > 0) out.write(buf, 0, n);
            is.close();
            String resp = new String(out.toByteArray(), StandardCharsets.UTF_8);
            Log.i(TAG, "trust HTTP " + code + " " + resp);
            return code == 200 ? "ok" : resp;
        } catch (Exception e) {
            Log.w(TAG, "trust failed", e);
            return null;
        }
    }
}
