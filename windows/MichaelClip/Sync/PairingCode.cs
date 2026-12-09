using System.Security.Cryptography;

namespace MichaelClip.Sync;

// MARK: - Pairing code, mirrors com.crosspaste.paste.PairingCode
// A 6-digit code the peer reads off this device's screen. It rotates on a
// timer and expires, so a code seen over a shoulder is only briefly useful.

public sealed class PairingCode
{
    public const int CodeLength = 6;
    public const int RotationSeconds = 300;
    public const int MaxAttempts = 5;
    public const int LockoutSeconds = 30;

    private static readonly Lazy<PairingCode> Lazy = new(() => new PairingCode());
    public static PairingCode Shared => Lazy.Value;

    private readonly object gate = new();
    private string currentCode = "";
    private DateTime rotatedAtUtc = DateTime.MinValue;
    private int failedAttempts;
    private DateTime lockedUntilUtc = DateTime.MinValue;
    /// Peers this device trusts. Persisted, because the automatic token
    /// recovery checks against this list and it used to live only in memory:
    /// a restart forgot every peer and recovery had nothing to authorize.
    private readonly HashSet<string> trusted = new();
    private const string TrustedKey = "mc.trustedPeers";

    public record VerifyResult(bool Valid, string? Reason);

    private PairingCode()
    {
        RestoreTrusted();
        Rotate();
    }

    private void RestoreTrusted()
    {
        var raw = SettingsStore.GetString(TrustedKey);
        if (string.IsNullOrEmpty(raw)) return;
        foreach (var id in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries))
 {
            var trimmed = id.Trim();
            if (trimmed.Length > 0) trusted.Add(trimmed);
        }
    }

    private void PersistTrusted()
    {
        lock (gate)
        {
            SettingsStore.Set(TrustedKey, string.Join("\n", trusted.OrderBy(x => x)));
        }
    }

    /// Whether this device already trusts the peer.
    public bool IsTrusted(string peerId)
    {
        if (string.IsNullOrEmpty(peerId)) return false;
        lock (gate) return trusted.Contains(peerId);
    }

    public string Current
    {
        get
        {
            lock (gate)
            {
                EnsureFresh();
                return currentCode;
            }
        }
    }

    private void EnsureFresh()
    {
        if (DateTime.UtcNow - rotatedAtUtc > TimeSpan.FromSeconds(RotationSeconds))
        {
            Rotate();
        }
    }

    private void Rotate()
    {
        lock (gate)
        {
            currentCode = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            rotatedAtUtc = DateTime.UtcNow;
            failedAttempts = 0;
            Log.Info("pairing code rotated");
        }
    }

    /// Validates a code as typed: it is compared as text so a leading zero is
    /// preserved, and a wrong code counts toward the brute-force lockout.
    public VerifyResult Verify(string submitted)
    {
        lock (gate)
        {
            EnsureFresh();

            if (DateTime.UtcNow < lockedUntilUtc)
            {
                var remaining = (int)(lockedUntilUtc - DateTime.UtcNow).TotalSeconds + 1;
                return new VerifyResult(false, $"too many attempts, locked for {remaining}s");
            }

            var trimmed = (submitted ?? "").Trim();
            if (trimmed.Length == CodeLength && trimmed == currentCode)
            {
                failedAttempts = 0;
                return new VerifyResult(true, null);
            }

            failedAttempts++;
            if (failedAttempts >= MaxAttempts)
            {
                lockedUntilUtc = DateTime.UtcNow.AddSeconds(LockoutSeconds);
                failedAttempts = 0;
                Rotate();
                return new VerifyResult(false, "too many attempts, code rotated");
            }

            return new VerifyResult(false, "invalid pairing code");
        }
    }

    public void Grant(string peerId)
    {
        lock (gate)
        {
            failedAttempts = 0;
            if (!string.IsNullOrEmpty(peerId)) trusted.Add(peerId);
        }
        PersistTrusted();
        Log.Info($"trust granted to {peerId}");
    }

    public void ForceRotate() => Rotate();
}
