using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - UDP broadcast discovery fallback
// mDNS works on most networks but not all: some routers isolate multicast,
// some OEM builds ship a dead mDNS daemon. Both ends therefore also speak
// this simple UDP protocol: a probe names the sender, and every peer that
// hears it answers directly. Mirrors BroadcastDiscovery on the other
// platforms so the implementations interoperate.

public sealed class BroadcastDiscovery : IDisposable
{
    public const int ProbePort = 13129;
    public const string Magic = "MICHAELCLIP-DISCOVER-V1";

    private static readonly Lazy<BroadcastDiscovery> Lazy = new(() => new BroadcastDiscovery());
    public static BroadcastDiscovery Shared => Lazy.Value;

    private UdpClient? listener;
    private System.Timers.Timer? timer;
    private readonly Dictionary<string, BroadcastPeer> found = new();
    private readonly Dictionary<string, DateTime> lastResolve = new();
    private readonly Dictionary<string, string> lastResolvedLog = new();
    private readonly Dictionary<string, string> lastFoundLog = new();
    private readonly Dictionary<string, DateTime> lastAnswer = new();
    private readonly object gate = new();

    /// At most one port resolve per peer inside this window.
    private const int ResolveThrottleSeconds = 5;

    /// A peer whose service is down gets a longer cooldown: a full sweep is
    /// 11 ports x 1 s, so re-running it on every 5 s UDP probe never finishes
    /// and floods the log. An explicit RetryResolve still bypasses this.
    private const int FailedResolveCooldownSeconds = 20;

    public event Action? PeersChanged;

    /// ResolveFailed distinguishes "still looking" from "looked and found
    /// nothing". Without it the UI shows "resolving port…" forever for a peer
    /// whose sync service is down, which looks like a hang and hides the fact
    /// that the user can diagnose or retry.
    public sealed record BroadcastPeer(string Name, string Host, int Port, bool ResolveFailed = false);

    public void Start()
    {
        Stop();
        try
        {
            listener = new UdpClient(ProbePort) { EnableBroadcast = true };
            _ = ListenLoop();
        }
        catch (Exception ex)
        {
            Log.Warn($"broadcast listener failed: {ex.Message}");
            listener = null;
        }

        timer = new System.Timers.Timer(5000) { AutoReset = true };
        timer.Elapsed += (_, _) => SendProbe();
        timer.Start();
        SendProbe();
    }

    private async Task ListenLoop()
    {
        while (listener != null)
        {
            try
            {
                var result = await listener.ReceiveAsync();
                var msg = Encoding.UTF8.GetString(result.Buffer);
                if (!msg.StartsWith(Magic, StringComparison.Ordinal)) continue;

                var parts = msg.Split('|', 2);
                if (parts.Length < 2) continue;
                var peerName = parts[1];
                if (peerName == DeviceIdentity.DeviceName) continue;

                var host = result.RemoteEndPoint.Address.ToString();
                // Our own probe comes back via 255.255.255.255 and is received
                // on every local interface (LAN + APIPA + virtual adapters).
                // Name filtering alone is not enough: an echo with any other
                // name would show up as a ghost device that never resolves.
                if (IsLocalAddress(result.RemoteEndPoint.Address)) continue;

                // Answer the probe so the peer learns about us too. A chatty peer can
                // send dozens of probes per second; answering every one burns
                // CPU for no benefit, so reply at most once per second per host.
                var answerNow = DateTime.UtcNow;
                var shouldAnswer = true;
                lock (gate)
                {
                    if (lastAnswer.TryGetValue(host, out var lastA) &&
                        (answerNow - lastA).TotalMilliseconds < 1000)
                    {
                        shouldAnswer = false;
                    }
                    else
                    {
                        lastAnswer[host] = answerNow;
                    }
                }
                if (shouldAnswer) SendAnswer(host);

                // The UDP probe port is NOT the peer's sync HTTP port. On the
                // Mac, the real CrossPaste app can own 13129, forcing this
                // app to fall back to an ephemeral port. Pairing/push must go
                // to the port the peer actually advertises, so resolve it
                // once over HTTP before recording the peer.
                //
                // A busy peer can probe dozens of times a second. Resolving
                // the port for every single packet floods the HTTP client and
                // the UI event, so throttle to one resolve per peer per window.
                var now = DateTime.UtcNow;
                lock (gate)
                {
                    if (lastResolve.TryGetValue(peerName, out var last))
                    {
                        var alreadyFailed = found.TryGetValue(peerName, out var failedPeer)
                            && failedPeer.ResolveFailed;
                        var window = alreadyFailed ? FailedResolveCooldownSeconds : ResolveThrottleSeconds;
                        if ((now - last).TotalSeconds < window) continue;
                    }
                    lastResolve[peerName] = now;
                    var existing = found.TryGetValue(peerName, out var cur) ? cur : null;
                    // Keep ResolveFailed across probes: otherwise every packet
                    // flips the row back to "resolving" and re-fires the UI.
                    if (existing == null)
                    {
                        found[peerName] = new BroadcastPeer(peerName, host, 0);
                    }
                    else if (existing.Host != host || (existing.Port > 0 && !existing.ResolveFailed))
                    {
                        // Address changed, or a resolved peer moved: clear stale state.
                        found[peerName] = new BroadcastPeer(peerName, host, 0);
                    }
                    // Port == 0 (failed or in-flight): leave the existing record
                    // and its ResolveFailed flag untouched.
                }
                lock (gate)
                {
                    var signature = $"{host}";
                    if (!lastFoundLog.TryGetValue(peerName, out var previous) || previous != signature)
                    {
                        lastFoundLog[peerName] = signature;
                        Log.Info($"found peer {peerName} at {host}, resolving sync port");
                    }
                }
                _ = ResolvePeerPortAsync(peerName, host);
            }
            catch (Exception ex) when (listener != null)
            {
                Log.Warn($"broadcast receive failed: {ex.Message}");
                await Task.Delay(1000);
            }
            catch
            {
                break;
            }
        }
    }

    /// Broadcast discovery only carries a name and an address: the probe port
    /// is fixed at 13129 on every platform, while the sync HTTP server may
    /// bind a neighbour or an ephemeral port when 13129 is taken. Probe the
    /// same candidate range the Windows server uses and read /sync/syncInfo;
    /// its port field is the authoritative value. Only accept a record whose
    /// device name matches, so our own server answering on 13129 is ignored.
    private async Task ResolvePeerPortAsync(string peerName, string host)
    {
        var candidates = new List<int> { ProbePort };
        for (var p = ProbePort + 1; p <= ProbePort + 5; p++) candidates.Add(p);
        // macOS falls back to an OS-assigned ephemeral port. The first
        // ephemeral port on macOS is 49152; include a small window so a
        // fallback listener can still be found when TXT records are missing.
        for (var p = 49152; p <= 49156; p++) candidates.Add(p);

        foreach (var port in candidates)
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(1));
                var info = await SyncClient.FetchSyncInfoAsync(host, port, cts.Token);
                if (info is null) continue;
                if (!string.Equals(info.EndpointInfo.DeviceName, peerName, StringComparison.Ordinal))
                    continue;

                var resolvedHost = info.EndpointInfo.PickBestHost() ?? host;
                var signature = $"{resolvedHost}:{port}";
                bool changed;
                bool stateChanged;
                lock (gate)
                {
                    // The UDP probe fires constantly; only log the first
                    // resolution and real address changes. The peer event
                    // still fires every time so the UI stays in sync.
                    changed = !lastResolvedLog.TryGetValue(peerName, out var previous)
                        || previous != signature;
                    stateChanged = !found.TryGetValue(peerName, out var old)
                        || old.Port != port || old.Host != resolvedHost || old.ResolveFailed;
                    lastResolvedLog[peerName] = signature;
                    found[peerName] = new BroadcastPeer(peerName, resolvedHost, port);
                    lastResolve.Remove(peerName); // recovered: allow an immediate future retry
                }
                if (changed) Log.Info($"resolved peer {peerName} at {resolvedHost}:{port}");
                if (stateChanged) PeersChanged?.Invoke();
                return;
            }
            catch (Exception ex)
            {
                Log.Warn($"port probe {host}:{port} failed: {ex.Message}");
            }
        }
        // Mark the peer as failed (instead of leaving Port == 0, which the UI
        // reads as "still resolving"). Only notify when the state actually
        // flips so a peer that is down does not rebuild the list every five
        // seconds; the next UDP probe still retries, and will clear this flag
        // the moment the service answers again.
        lock (gate)
        {
            if (!found.TryGetValue(peerName, out var cur) || cur.Host != host)
            {
                found[peerName] = new BroadcastPeer(peerName, host, 0, ResolveFailed: true);
            }
            else if (!cur.ResolveFailed)
            {
                found[peerName] = cur with { ResolveFailed = true };
            }
            else
            {
                return; // already failed and UI already told
            }
        }
        Log.Warn($"could not resolve sync port for {peerName} at {host}");
        PeersChanged?.Invoke();
    }

    /// Forces an immediate port re-resolve for a peer the user asked to retry.
    /// Discovery normally throttles probes to once per ResolveThrottleSeconds;
    /// an explicit tap should bypass that window.
    public void RetryResolve(string peerName)
    {
        string? host;
        lock (gate)
        {
            if (!found.TryGetValue(peerName, out var peer)) return;
            host = peer.Host;
            lastResolve.Remove(peerName);
        }
        if (host is { Length: > 0 }) _ = ResolvePeerPortAsync(peerName, host);
    }

    private bool IsLocalAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;

        // Enumerating the NICs on every received packet was a measurable cost
        // on a chatty network: a probe storm meant dozens of
        // GetAllNetworkInterfaces calls per second. The set changes rarely, so
        // it is cached for half a minute.
        var now = DateTime.UtcNow;
        var set = localAddresses;
        if (set == null || (now - localAddressesAt).TotalSeconds > 30)
        {
            var fresh = new HashSet<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        fresh.Add(ua.Address);
                    }
                }
            }
            catch
            {
                // Fall through with whatever was collected.
            }
            localAddresses = set = fresh;
            localAddressesAt = now;
        }
        return set.Contains(address);
    }

    private HashSet<IPAddress>? localAddresses;
    private DateTime localAddressesAt;

    private void SendProbe()
    {
        var payload = ProbePayload();
        foreach (var target in BroadcastTargetsCached())
        {
            Send(payload, target);
        }
    }

    /// NIC enumeration is not free; the broadcast set changes only when the
    /// network does, so it is cached for half a minute.
    private List<string> BroadcastTargetsCached()
    {
        var now = DateTime.UtcNow;
        if (broadcastTargets != null && (now - broadcastTargetsAt).TotalSeconds < 30)
        {
            return broadcastTargets;
        }
        broadcastTargetsAt = now;
        return broadcastTargets = NetworkInfo.BroadcastTargets();
    }

    private List<string>? broadcastTargets;
    private DateTime broadcastTargetsAt;

    private void SendAnswer(string host)
    {
        Send(ProbePayload(), host);
    }

    /// The probe body is identical for every send; building it once removes an
    /// allocation per target per tick.
    private byte[] ProbePayload()
    {
        var name = DeviceIdentity.DeviceName;
        var cached = probePayload;
        if (cached != null && probePayloadName == name) return cached;
        probePayloadName = name;
        return probePayload = Encoding.UTF8.GetBytes(Magic + "|" + name);
    }

    private byte[]? probePayload;
    private string probePayloadName = "";

    private void Send(byte[] payload, string host)
    {
        try
        {
            UdpClient client;
            lock (sendGate)
            {
                // One long-lived socket instead of a new UdpClient (handle +
                // buffers + finalizer) per packet, several times a minute.
                sender ??= new UdpClient { EnableBroadcast = true };
                client = sender;
            }
            client.Send(payload, payload.Length, new IPEndPoint(IPAddress.Parse(host), ProbePort));
        }
        catch (Exception ex)
        {
            Log.Warn($"broadcast send to {host} failed: {ex.Message}");
            lock (sendGate)
            {
                sender?.Dispose();
                sender = null;
            }
        }
    }

    private readonly object sendGate = new();
    private UdpClient? sender;

    public List<BroadcastPeer> Peers
    {
        get
        {
            lock (gate) return found.Values.ToList();
        }
    }

    public void Stop()
    {
        timer?.Stop();
        timer?.Dispose();
        timer = null;
        try { listener?.Close(); } catch { /* ignore */ }
        listener = null;
        lock (sendGate)
        {
            sender?.Dispose();
            sender = null;
        }
        lock (gate) found.Clear();
    }

    public void Dispose() => Stop();
}
