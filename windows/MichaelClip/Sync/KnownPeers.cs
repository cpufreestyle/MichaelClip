using System.Text.Json;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - Known peers, mirrors com.crosspaste.paste.SyncRuntimeInfoEntity
// Addresses of devices we have already paired with, so they stay reachable
// when discovery is not: a router that blocks multicast, a sleeping peer,
// or a dead mDNS daemon. Discovery remains the primary path; this is only
// a fallback and a place to retry.

public sealed class KnownPeer
{
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; }

    /// The peer's own app instance id. The relay excludes the origin by
    /// comparing it, so this must be the peer's, never ours.
    public string AppInstanceId { get; set; } = "";

    /// Token the peer issued us when we paired. Empty for legacy entries
    /// recorded before peer tokens existed; those must re-pair to push again.
    public string? PeerToken { get; set; }
}

public static class KnownPeers
{
    private const string Key = "mc.knownPeers";
    private static readonly object Gate = new();

    private static List<KnownPeer> Load()
    {
        var raw = SettingsStore.GetString(Key);
        if (string.IsNullOrEmpty(raw)) return new List<KnownPeer>();
        try
        {
            return JsonSerializer.Deserialize<List<KnownPeer>>(raw) ?? new List<KnownPeer>();
        }
        catch
        {
            return new List<KnownPeer>();
        }
    }

    private static void Save(List<KnownPeer> peers) =>
        SettingsStore.Set(Key, JsonSerializer.Serialize(peers));

    public static List<KnownPeer> All
    {
        get
        {
            lock (Gate) return Load();
        }
    }

    public static void Record(KnownPeer peer)
    {
        lock (Gate)
        {
            var list = Load().Where(p => p.DeviceId != peer.DeviceId).ToList();
            list.Insert(0, peer);
            Save(list);
        }
        Log.Info($"recorded peer {peer.DeviceName} at {peer.Host}:{peer.Port}");
    }

    /// Stores (or clears) the token a peer issued us at pairing time.
    public static void SavePeerToken(string host, int port, string token,
                                     string peerAppInstanceId = "")
    {
        lock (Gate)
        {
            var list = Load();
            // Prefer the row that identifies the peer, so the token lands on
            // the same row the relay later pushes through. Matching on
            // address alone put it on whichever row came first, which for a
            // machine paired twice was the one without a token.
            int idx = -1;
            if (!string.IsNullOrEmpty(peerAppInstanceId))
            {
                idx = list.FindIndex(p =>
                    p.DeviceId == peerAppInstanceId || p.AppInstanceId == peerAppInstanceId);
            }
            if (idx < 0)
            {
                idx = list.FindIndex(p =>
                    p.Host == host && p.Port == port && string.IsNullOrEmpty(p.PeerToken));
                if (idx < 0) idx = list.FindIndex(p => p.Host == host && p.Port == port);
            }
            if (idx < 0) return;
            list[idx].PeerToken = string.IsNullOrEmpty(token) ? null : token;
            // Record the identity alongside the token, so a later lookup by
            // address can find the token even if the address changed.
            if (!string.IsNullOrEmpty(peerAppInstanceId))
            {
                list[idx].DeviceId = peerAppInstanceId;
                list[idx].AppInstanceId = peerAppInstanceId;
            }
            Save(list);
        }
    }

    /// Points a remembered row at a freshly discovered address. A laptop that
    /// changes IP keeps its device id, and the stale row otherwise makes every
    /// push fail with a connection error until the user re-pairs.
    public static void UpdateAddress(string deviceId, string host, int port,
                                     string? appId = null)
    {
        if (string.IsNullOrEmpty(deviceId) && string.IsNullOrEmpty(appId)) return;
        lock (Gate)
        {
            var list = Load();
            // Discovery reports the peer's device id while rows are usually
            // keyed by its app instance id, and on Android those differ.
            // Matching only one of them left a peer that changed address
            // pointing at a dead IP forever.
            var idx = list.FindIndex(p =>
                p.DeviceId == deviceId
                || (!string.IsNullOrEmpty(p.AppInstanceId) && p.AppInstanceId == deviceId)
                || (!string.IsNullOrEmpty(appId)
                    && (p.AppInstanceId == appId || p.DeviceId == appId)));
            if (idx < 0) return;
            if (list[idx].Host == host && list[idx].Port == port) return;
            list[idx].Host = host;
            list[idx].Port = port;
            Save(list);
        }
        Log.Info($"peer {deviceId} moved to {host}:{port}");
    }

    /// Corrects the app instance id stored for a peer. Pairings recorded
    /// before the relay fix stored our own id there, which made the origin
    /// exclusion never match. A push carries the peer's real id, so the
    /// record repairs itself the first time it is used.
    public static void AdoptPeerAppInstanceId(string host, int port, string appInstanceId)
    {
        if (string.IsNullOrEmpty(appInstanceId)) return;
        lock (Gate)
        {
            var list = Load();
            var idx = list.FindIndex(p =>
                p.DeviceId == appInstanceId
                || (!string.IsNullOrEmpty(p.AppInstanceId) && p.AppInstanceId == appInstanceId)
                || (p.Host == host && p.Port == port));
            if (idx < 0) return;

            list[idx].AppInstanceId = appInstanceId;
            // Re-key a legacy row from its address to the peer's identity, so
            // later address updates and origin exclusion both match.
            if (list[idx].DeviceId != appInstanceId)
            {
                list[idx].DeviceId = appInstanceId;
            }
            // The address is deliberately not taken from the request. The id in
            // the payload is the paste's author, which for a relayed item is not
            // the machine that connected, so learning the address here recorded
            // "A lives at B's IP" whenever a copy was relayed through a third
            // device, and later pushes to A went to B with B's token. Addresses
            // belong to UpdateAddress, which is driven by discovery and knows
            // the endpoint it resolved.
            Save(list);
        }
        Log.Info($"peer at {host}:{port} identified as {appInstanceId}");
    }

    public static void Forget(string deviceId)
    {
        lock (Gate)
        {
            PeerTokens.Revoke(deviceId);
            Save(Load().Where(p => p.DeviceId != deviceId).ToList());
        }
    }

    public static string? TokenFor(string host, int port)
    {
        var peers = All;
        // A row for this address that actually carries a token. Taking the
        // first row by address and giving up when it has no token was the
        // bug: the same machine can be stored twice (once before peer tokens
        // existed, once after) and the row without a token comes first, so
        // the request went out without one and the peer answered 403. The
        // pushes that did work were the ones to a host with a single row
        // carrying a token, which is why the symptom looked intermittent.
        var peer = peers.FirstOrDefault(p =>
            p.Host == host && p.Port == port && !string.IsNullOrEmpty(p.PeerToken));
        if (peer is { PeerToken: { } t } && !string.IsNullOrEmpty(t)) return t;

        // Same host, different recorded port: the peer moved or the row was
        // written with an ephemeral port.
        peer = peers.FirstOrDefault(p =>
            p.Host == host && !string.IsNullOrEmpty(p.PeerToken));
        if (peer is { PeerToken: { } t2 } && !string.IsNullOrEmpty(t2)) return t2;
        return null;
    }
    /// The app instance id recorded for a peer at this address.
    public static string AppInstanceIdAt(string host)
    {
        var rows = All.Where(p => p.Host == host).ToList();
        foreach (var row in rows)
        {
            if (!string.IsNullOrEmpty(row.AppInstanceId)) return row.AppInstanceId;
        }
        return rows.FirstOrDefault()?.DeviceId ?? "";
    }

}
