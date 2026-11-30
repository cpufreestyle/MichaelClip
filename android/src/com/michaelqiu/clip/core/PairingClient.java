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
            // The peer reads the client's app instance id from the body, not
            // from a header: it keys the issued token by this value, and a
            // header-only client gets keyed by its public key instead, so the
            // token it just received is then rejected on every /sync/paste.
            body.put("appInstanceId", DeviceIdentity.appInstanceId());

            byte[] payload = body.toString().getBytes(StandardCharsets.UTF_8);
            URL url = new URL("http://" + host + ":" + port + "/sync/trust");
            HttpURLConnection conn = (HttpURLConnection) url.openConnection();
            conn.setRequestMethod("POST");
            conn.setDoOutput(true);
            conn.setConnectTimeout(5000);
            conn.setReadTimeout(5000);
            conn.setRequestProperty("Content-Type", "application/json");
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
            // Return the raw body on success: it carries the one-time token
            // the peer keys /sync/paste by, and the caller must store it.
            // Returning a literal "ok" here dropped the token, so every later
            // push from this device was rejected with 403 "not paired".
            // Failures are tagged so the caller can tell them apart without
            // parsing the body.
            if (code >= 200 && code < 300) {
                return resp;
            }
            return "error:" + resp;
        } catch (Exception e) {
            Log.w(TAG, "trust failed", e);
            return null;
        }
    }
}
