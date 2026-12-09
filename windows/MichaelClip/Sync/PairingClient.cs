using System.Text;
using System.Net.Http;
using System.Text.Json;

namespace MichaelClip.Sync;

// MARK: - Pairing client, mirrors com.crosspaste.net.clientapi.SyncClientApi.trust
// Wire structs match com.crosspaste.dto.secure.*

public sealed class PairingClient
{
    private static readonly Lazy<PairingClient> Lazy = new(() => new PairingClient());
    public static PairingClient Shared => Lazy.Value;

    public string Status { get; private set; } = "Not paired";
    public string? LastError { get; private set; }

    /// Why the last pairing attempt failed, in terms the UI can translate.
    /// The peer rotates its code every few minutes, so "expired" is a routine
    /// outcome and deserves its own message rather than a raw HTTP body.
    public enum TrustFailure { None, CodeExpired, CodeRejected, Network, Other }

    public TrustFailure LastFailure { get; private set; } = TrustFailure.None;

    // Same reasoning as SyncClient: LAN traffic must never go through a proxy.
    private static readonly HttpClient Http = SyncClient.CreateLanClient(TimeSpan.FromSeconds(5));

    /// POST /sync/trust. Returns the token the peer issued, or null on failure.
    public async Task<string?> TrustAsync(string host, int port, string token,
        string peerAppInstanceId = "", string peerDeviceId = "")
    {
        // Validate the digits as typed: a code may start with zero, and
        // converting to an int first would drop that zero and make a valid
        // 6-digit code look 5 digits long.
        var trimmed = (token ?? "").Trim();
        if (trimmed.Length != PairingCode.CodeLength || !trimmed.All(char.IsDigit))
        {
            Status = "Waiting for code";
            LastError = "Enter the 6-digit code shown by the other device";
            return null;
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var signPub = SecureIdentity.Shared.SignPublicKeyBase64;
        var cryptPub = SecureIdentity.Shared.CryptPublicKeyBase64;

        // Canonical payload: signPublicKey || cryptPublicKey || token || timestamp
        var canonical = signPub + cryptPub + trimmed + timestamp;
        var signature = SecureIdentity.Shared.SignText(canonical);

        var body = JsonSerializer.Serialize(new
        {
            pairingRequest = new
            {
                signPublicKey = signPub,
                cryptPublicKey = cryptPub,
                token = int.Parse(trimmed),
                timestamp
            },
            signature,
            // The peer keys the token it issues by this value, and it reads it
            // from the body. Sending it only as a header leaves the peer to
            // fall back to our public key, and the token we just received is
            // then rejected on the very next /sync/paste.
            appInstanceId = DeviceIdentity.AppInstanceId
        });

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"http://{host}:{port}/sync/trust")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("appInstanceId", DeviceIdentity.AppInstanceId);

            var response = await Http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                var peerToken = JsonDocument.Parse(text).RootElement
                    .TryGetProperty("token", out var t) ? t.GetString() ?? "" : "";

                KnownPeers.SavePeerToken(host, port, peerToken, peerAppInstanceId);
                Status = "Trusted";
                LastError = null;
                LastFailure = TrustFailure.None;

                // Remember the address so this peer stays reachable when
                // discovery is not. The app instance id has to be the peer's,
                // not ours: the relay excludes the origin by comparing it.
                // Key the row by the peer's device id when discovery supplied
                // it, so a peer that later changes address can still be
                // matched. Legacy rows are keyed by address.
                var rowId = string.IsNullOrEmpty(peerDeviceId)
                    ? (string.IsNullOrEmpty(peerAppInstanceId) ? host : peerAppInstanceId)
                    : peerDeviceId;

                KnownPeers.Record(new KnownPeer
                {
                    DeviceId = rowId,
                    DeviceName = host,
                    Host = host,
                    Port = port,
                    AppInstanceId = string.IsNullOrEmpty(peerAppInstanceId) ? host : peerAppInstanceId,
                    PeerToken = peerToken
                });

                return peerToken;
            }

            Status = "Rejected";
            LastError = $"HTTP {(int)response.StatusCode} {text}";
            // The peer rotates its 6-digit code every few minutes; typing the
            // previous one is by far the most common failure, so tell it apart
            // from a plain rejection instead of showing the raw JSON body.
            LastFailure = text.Contains("expired", StringComparison.OrdinalIgnoreCase)
                ? TrustFailure.CodeExpired
                : (int)response.StatusCode == 403
                    ? TrustFailure.CodeRejected
                    : TrustFailure.Other;
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn($"trust failed: {ex.Message}");
            Status = "Failed";
            LastFailure = TrustFailure.Network;
            LastError = ex.Message;
            return null;
        }
    }
}
