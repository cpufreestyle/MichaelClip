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

    public void Forward(PasteData item, string originId)
    {
        var peers = KnownPeers.All;
        if (peers.Count == 0) return;
        var origin = string.IsNullOrEmpty(originId) ? item.AppInstanceId : originId;

        _ = Task.Run(async () =>
        {
            foreach (var peer in peers)
            {
                if (peer.AppInstanceId == origin) continue;
                await SyncClient.PushPasteAsync(item, peer.Host, peer.Port, origin);
            }
        });
    }
}
