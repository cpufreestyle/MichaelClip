using System.Net;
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

                // Answer the probe so the peer learns about us too.
                SendAnswer(host);

                lock (gate)
                {
                    if (!found.ContainsKey(peerName))
                    {
                        found[peerName] = new BroadcastPeer(peerName, host, ProbePort);
                    }
                    else
                    {
                        found[peerName] = new BroadcastPeer(peerName, host, ProbePort);
                    }
                }
                Log.Info($"found peer {peerName} at {host}");
                PeersChanged?.Invoke();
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
