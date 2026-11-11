using System.Security.Cryptography;
using System.Text;
using MichaelClip.Sync;

namespace MichaelClip.Sync;

// MARK: - Peer tokens
// Pairing proves the peer could read the 6-digit code; the token issued in
// that exchange is what actually gates the sync routes. Every trusted peer
// stores its token and presents it as X-MC-Token on /sync/paste and
// /pull/paste. Tokens are random per pairing and persist across restarts.

public static class PeerTokens
{
    private const string Key = "mc.peerTokens";

    private static Dictionary<string, string> Store
    {
        get
        {
            var raw = SettingsStore.GetString(Key);
            if (string.IsNullOrEmpty(raw)) return new Dictionary<string, string>();
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(raw)
                       ?? new Dictionary<string, string>();
            }
            catch
            {
                return new Dictionary<string, string>();
            }
        }
        set => SettingsStore.Set(Key, System.Text.Json.JsonSerializer.Serialize(value));
    }

    /// Issues (or re-issues) the token a peer id must present.
    public static string Issue(string peerId)
    {
        if (string.IsNullOrEmpty(peerId)) return "";
        var token = Guid.NewGuid().ToString("N");
        var current = Store;
        current[peerId] = token;
        Store = current;
        Log.Info($"issued sync token to {peerId}");
        return token;
    }

    /// Revokes access when a device is unpaired on the devices screen.
    public static void Revoke(string peerId)
    {
        var current = Store;
        if (current.Remove(peerId))
        {
            Store = current;
        }
    }

    public static bool IsValid(string token, string peerId)
    {
        var store = Store;
        if (!store.TryGetValue(peerId, out var expected) || string.IsNullOrEmpty(expected)) return false;
        // Constant-time compare; the token is the only secret on the route.
        return FixedTimeEquals(token, expected);
    }

    private static bool FixedTimeEquals(string a, string b)
    {
        var ab = Encoding.UTF8.GetBytes(a ?? "");
        var bb = Encoding.UTF8.GetBytes(b ?? "");
        if (ab.Length != bb.Length) return false;
        var diff = 0;
        for (var i = 0; i < ab.Length; i++) diff |= ab[i] ^ bb[i];
        return diff == 0;
    }
}
