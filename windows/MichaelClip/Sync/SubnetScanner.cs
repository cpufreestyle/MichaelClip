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

    /// A TCP sweep runs every minute. Logging the same device at the same
    /// address each time filled the history log faster than any other source.
    private static readonly Dictionary<string, string> LastScanLog = new();
    private static readonly object LogGate = new();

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
            var infos = NetworkInfo.LocalHostInfoList();
            var prefixes = infos
                .Select(h => h.HostAddress)
                .Where(a => !string.IsNullOrWhiteSpace(a))
                // APIPA (169.254/16) means DHCP failed on that adapter: there
                // is no usable network behind it, so sweeping its /24 is pure
                // waste. This machine reports four such adapters, which made a
                // sweep cover three /24s instead of the one real LAN.
                .Where(a => !a.StartsWith("169.254.", StringComparison.Ordinal))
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
            var localAddresses = infos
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

    /// <summary>Outcome of one TCP connect attempt.</summary>
    private enum Probe
    {
        /// The port answered (or actively rejected) our connection.
        Answered,
        /// Nothing came back inside the budget: the address is dead.
        TimedOut
    }

    private async Task ProbeHostAsync(string host, SemaphoreSlim sem)
    {
        foreach (var port in Ports)
        {
            var (outcome, open) = await TryConnectAsync(host, port, sem);

            // A timeout means no host at this address at all. Trying the other
            // ten ports would burn another 280 ms each, which is what made a
            // sweep of a mostly empty /24 take seconds and allocate a timer per
            // attempt. Stop at the first silent address; only an explicit
            // rejection (host is up, port closed) is worth another port.
            if (outcome == Probe.TimedOut) return;

            if (!open) continue;
            if (await TryRegisterAsync(host, port)) return;
        }
    }

    private static async Task<(Probe Outcome, bool Open)> TryConnectAsync(
        string host, int port, SemaphoreSlim sem)
    {
        await sem.WaitAsync();
        try
        {
            using var tcp = new TcpClient();
            using var cts = new CancellationTokenSource(ConnectTimeout);
            try
            {
                // Cancellation aborts the pending connect, so no Timer object
                // is allocated per probe the way Task.Delay did.
                await tcp.ConnectAsync(host, port, cts.Token);
                return (Probe.Answered, tcp.Connected);
            }
            catch (Exception) when (cts.IsCancellationRequested)
            {
                return (Probe.TimedOut, false);
            }
            catch (SocketException ex)
            {
                // Only a refusal (or a reset) proves the address is live.
                // HostUnreachable / NetworkUnreachable mean nothing answered,
                // which is the same conclusion as a timeout.
                var alive = ex.SocketErrorCode is SocketError.ConnectionRefused
                    or SocketError.ConnectionReset;
                return (alive ? Probe.Answered : Probe.TimedOut, false);
            }
            catch
            {
                return (Probe.Answered, false);
            }
        }
        finally
        {
            sem.Release();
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
            var signature = $"{host}:{port}";
            var key = info.EndpointInfo.DeviceId;
            lock (LogGate)
            {
                if (LastScanLog.TryGetValue(key, out var previous) && previous == signature)
                    return true;
                LastScanLog[key] = signature;
            }
            Log.Info($"scan found {info.EndpointInfo.DeviceName} at {signature}");
            return true;
        }
        catch
        {
            return false;
        }
    }
}
