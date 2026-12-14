using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - Paste relay
// When a paste arrives from one peer, every other paired peer should get it
// too, or a Mac-to-phone push never reaches the watch. One hop only: the
// origin is excluded and each receiving device relays at most once (its own
// duplicate check on hash drops the rebroadcast it gets back).

public sealed class PasteRelay
{
    private static readonly Lazy<PasteRelay> Lazy = new(() => new PasteRelay());
    public static PasteRelay Shared => Lazy.Value;

    /// A paired peer can go offline while its record stays in knownPeers.
    /// Relaying every captured paste to that dead address produced a failed
    /// HTTP call (and a WARN line) on every clipboard change — one peer down
    /// turned into continuous noise. Skip a peer briefly after a failed relay,
    /// then try again so it recovers automatically when it comes back.
    internal static readonly TimeSpan FailureBackoff = TimeSpan.FromSeconds(60);

    /// Pure form of the cooldown check, kept separate so the policy can be
    /// tested without spinning up the network client.
    internal static bool IsCoolingDown(DateTime failedAt, DateTime now)
        => now < failedAt + FailureBackoff;

    private readonly Dictionary<string, DateTime> failedUntil = new();
    private readonly object gate = new();

    private bool ShouldTry(string host, int port, DateTime now)
    {
        var key = $"{host}:{port}";
        lock (gate)
        {
            return !failedUntil.TryGetValue(key, out var until) || now >= until;
        }
    }

    private void MarkFailed(string host, int port, DateTime now)
    {
        var key = $"{host}:{port}";
        lock (gate) failedUntil[key] = now + FailureBackoff;
    }

    private void MarkSuccess(string host, int port)
    {
        var key = $"{host}:{port}";
        lock (gate) failedUntil.Remove(key);
    }

    public void Forward(PasteData item, string originId)
    {
        var peers = KnownPeers.All;
        if (peers.Count == 0) return;
        var origin = string.IsNullOrEmpty(originId) ? item.AppInstanceId : originId;
        var now = DateTime.UtcNow;

        _ = Task.Run(async () =>
        {
            foreach (var peer in peers)
            {
                if (peer.AppInstanceId == origin) continue;
                if (!ShouldTry(peer.Host, peer.Port, now)) continue;

                var ok = await SyncClient.PushPasteAsync(item, peer.Host, peer.Port, origin);
                if (ok) MarkSuccess(peer.Host, peer.Port);
                else MarkFailed(peer.Host, peer.Port, DateTime.UtcNow);
            }
        });
    }
}
