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
    private readonly object gate = new();

    public event Action? PeersChanged;

    public sealed record BroadcastPeer(string Name, string Host, int Port);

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

                // Answer the probe so the peer learns about us too.
                SendAnswer(host);

                // The UDP probe port is NOT the peer's sync HTTP port. On the
                // Mac, the real CrossPaste app can own 13129, forcing this
                // app to fall back to an ephemeral port. Pairing/push must go
                // to the port the peer actually advertises, so resolve it
                // once over HTTP before recording the peer.
                lock (gate)
                {
                    found[peerName] = new BroadcastPeer(peerName, host, 0);
                }
                Log.Info($"found peer {peerName} at {host}, resolving sync port");
                PeersChanged?.Invoke();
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
                lock (gate)
                {
                    found[peerName] = new BroadcastPeer(peerName, resolvedHost, port);
                }
                Log.Info($"resolved peer {peerName} at {resolvedHost}:{port}");
                PeersChanged?.Invoke();
                return;
            }
            catch (Exception ex)
            {
                Log.Warn($"port probe {host}:{port} failed: {ex.Message}");
            }
        }
        Log.Warn($"could not resolve sync port for {peerName} at {host}");
    }

    private static bool IsLocalAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.Equals(address)) return true;
            }
        }
        return false;
    }

    private void SendProbe()
    {
        var payload = Encoding.UTF8.GetBytes(Magic + "|" + DeviceIdentity.DeviceName);
        foreach (var target in NetworkInfo.BroadcastTargets())
        {
            Send(payload, target);
        }
    }

    private void SendAnswer(string host)
    {
        var payload = Encoding.UTF8.GetBytes(Magic + "|" + DeviceIdentity.DeviceName);
        Send(payload, host);
    }

    private void Send(byte[] payload, string host)
    {
        try
        {
            using var client = new UdpClient { EnableBroadcast = true };
            client.Send(payload, payload.Length, new IPEndPoint(IPAddress.Parse(host), ProbePort));
        }
        catch (Exception ex)
        {
            Log.Warn($"broadcast send to {host} failed: {ex.Message}");
        }
    }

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
        lock (gate) found.Clear();
    }

    public void Dispose() => Stop();
}
