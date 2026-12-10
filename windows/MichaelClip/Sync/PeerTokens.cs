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

    /// The token a peer id must present, issued only if it has none yet.
    ///
    /// A repeated pairing must not rotate the token: the peer that asks to
    /// be trusted is handed the token, but the other side — the device that
    /// submitted the pairing code — keeps the token it was given earlier
    /// and never learns about the new one. Rotating here invalidated that
    /// side's token, and its next push was answered with 403 until the
    /// pairing was repeated from the other direction. Keeping the token
    /// stable means both sides hold the same one.
    public static string IssueIfNeeded(string peerId)
    {
        if (string.IsNullOrEmpty(peerId)) return "";
        var store = Store;
        if (store.TryGetValue(peerId, out var existing) && !string.IsNullOrEmpty(existing))
        {
            return existing;
        }
        return Issue(peerId);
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

    /// <summary>
    /// True when this device already issued a token to that peer. Tokens are
    /// only minted after a pairing code has been verified, so this is proof of
    /// a completed pairing on its own. /sync/token accepts it as an alternative
    /// to the trust list: the two are stored separately, have been observed to
    /// disagree, and a peer missing from the trust list could otherwise never
    /// recover after a storage reset on its own side.
    /// </summary>
    public static bool HasToken(string peerId)
    {
        if (string.IsNullOrEmpty(peerId)) return false;
        return Store.TryGetValue(peerId, out var expected) && !string.IsNullOrEmpty(expected);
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
