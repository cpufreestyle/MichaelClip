using System.Net.Sockets;

namespace MichaelClip.Sync;

// MARK: - TCP subnet scan fallback
// mDNS multicast and the UDP probe both need the access point to forward
// broadcast/multicast frames. Corporate and hotel Wi-Fi routinely drop them
// (client isolation, multicast filtering), which leaves the app showing only
// the peers that happen to probe us first. A plain TCP connect to the sync
// port on every address of our own /24 works even there, so it runs as a
// last resort whenever the cheap discovery paths find nothing new.

public sealed class SubnetScanner
{
    public static SubnetScanner Shared { get; } = new();

    /// Ports every platform binds: the probe port, its neighbours when it is
    /// taken, and the ephemeral window macOS falls back to.
    private static readonly int[] Ports =
    {
        13129, 13130, 13131, 13132, 13133, 13134,
        49152, 49153, 49154, 49155, 49156
    };

    /// A connect that has not completed by now is treated as no host.
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(280);

    private const int Parallelism = 64;

    // Serialises scans instead of dropping concurrent calls: the manual refresh
// button must return a fresh sweep, not whatever the minute timer started.
    private readonly SemaphoreSlim gate = new(1, 1);

    public bool IsScanning => gate.CurrentCount == 0;

    /// Scans the local /24 once. Concurrent calls queue behind each other.
    public async Task ScanAsync()
    {
        await gate.WaitAsync();
        try
        {
            var prefixes = NetworkInfo.LocalHostInfoList()
                .Select(h => h.HostAddress)
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a =>
                {
                    var parts = a.Split('.');
                    return parts.Length == 4 ? $"{parts[0]}.{parts[1]}.{parts[2]}" : null;
                })
                .Where(p => p != null)
                .Distinct()
                .ToList();

            if (prefixes.Count == 0) return;

            // Our own listener answers on every local address; probing those
            // just wastes ticks (and used to surface our own virtual adapters
            // as phantom peers).
            var localAddresses = NetworkInfo.LocalHostInfoList()
                .Select(h => h.HostAddress)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Log.Info($"subnet scan start ({prefixes.Count} subnet(s))");
            var sem = new SemaphoreSlim(Parallelism);
            var tasks = new List<Task>();
            foreach (var prefix in prefixes)
            {
                for (var i = 1; i <= 254; i++)
                {
                    var host = $"{prefix}.{i}";
                    if (localAddresses.Contains(host)) continue;
                    tasks.Add(ProbeHostAsync(host, sem));
                }
            }
            await Task.WhenAll(tasks);
            Log.Info("subnet scan done");
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ProbeHostAsync(string host, SemaphoreSlim sem)
    {
        foreach (var port in Ports)
        {
            await sem.WaitAsync();
            var reachable = false;
            try
            {
                using var tcp = new TcpClient();
                var connect = tcp.ConnectAsync(host, port);
                var finished = await Task.WhenAny(connect, Task.Delay(ConnectTimeout));
                reachable = finished == connect && tcp.Connected;
            }
            catch
            {
                // Connection refused / host down: nothing to do.
            }
            finally
            {
                sem.Release();
            }

            if (!reachable) continue;
            if (await TryRegisterAsync(host, port)) return;
        }
    }

    /// Reads /sync/syncInfo and files the device under its own id. Returns
    /// true when the host turned out to be a peer we care about.
    private static async Task<bool> TryRegisterAsync(string host, int port)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var info = await SyncClient.FetchSyncInfoAsync(host, port, cts.Token);
            if (info is null) return false;

            // Our own listener answers on every local interface too.
            if (string.Equals(info.EndpointInfo.DeviceId, DeviceIdentity.DeviceId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            MdnsBrowser.Shared.MergeScanned(new MdnsBrowser.DiscoveredDevice
            {
                Endpoint = info,
                ResolvedHost = host,
                ResolvedPort = port
            });
            Log.Info($"scan found {info.EndpointInfo.DeviceName} at {host}:{port}");
            return true;
        }
        catch
        {
            return false;
        }
    }
}