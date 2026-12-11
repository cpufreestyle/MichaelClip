using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Text;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - mDNS browsing, mirrors DesktopPasteBonjourService
// Queries the _crosspasteService._tcp.local. group and decodes the SyncInfo
// peers advertise. The TXT record carries the JSON Base64-encoded and
// chunked, exactly as the Kotlin and Swift implementations build it.
//
// Implemented directly over UDP multicast rather than through a library so
// the build stays offline and the wire handling stays visible.

public sealed class MdnsBrowser : IDisposable
{
    public const string ServiceType = "_crosspasteService._tcp";
    public const string MdnsAddress = "224.0.0.251";
    public const int MdnsPort = 5353;

    /// The port the sync server prefers, used when reading SyncInfo over HTTP.
    private const int PreferredSyncPort = 13129;

    private static readonly Lazy<MdnsBrowser> Lazy = new(() => new MdnsBrowser());
    public static MdnsBrowser Shared => Lazy.Value;

    private Socket? socket;
    private System.Timers.Timer? timer;
    private readonly Dictionary<string, DiscoveredDevice> devices = new();
    private readonly Dictionary<string, DateTime> scannedAt = new();
    private readonly object gate = new();

    // One HTTP sweep per host at a time, and a cool-down after a sweep that
    // found nothing. Without both, a peer that is up but wedged gets re-probed
    // by every PTR round (5 s) while a sweep can take 11 s, so two or three
    // overlap and the log fills with the same eleven failures.
    private readonly HashSet<string> fetching = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> failedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly object fetchGate = new();
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromSeconds(20);

    public event Action? DevicesChanged;

    public sealed class DiscoveredDevice
    {
        public required SyncInfo Endpoint { get; init; }
        public string? ResolvedHost { get; init; }
        public int ResolvedPort { get; init; }

        public string Id => Endpoint.EndpointInfo.DeviceId;
    }

    public void Start()
    {
        if (socket != null) return;

        try
        {
            // Bind to an ephemeral port, not 5353. Binding the well-known port
            // makes the socket receive its own multicast queries echoed back
            // (and on a host that already runs an mDNS responder, nothing at
            // all), which looks exactly like "no peers found".
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, 0));

            // Join the multicast group on every live IPv4 interface. A plain
            // MulticastOption(group) picks the default interface only, which
            // on macOS often receives nothing when several are up.
            foreach (var address in NetworkInfo.LocalHostInfoList().Select(h => h.HostAddress))
            {
                try
                {
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                        new MulticastOption(IPAddress.Parse(MdnsAddress), IPAddress.Parse(address)));
                }
                catch (Exception ex)
                {
                    Log.Warn($"mDNS join on {address} failed: {ex.Message}");
                }
            }

            Log.Info("mDNS browser started");
        }
        catch (Exception ex)
        {
            Log.Warn($"mDNS bind failed: {ex.Message}");
            socket = null;
        }

        // Re-query periodically so a peer that joins later is found.
        timer = new System.Timers.Timer(5000) { AutoReset = true };
        timer.Elapsed += (_, _) => Query();
        timer.Start();
        Query();
        _ = ReceiveLoop();
    }

    private void Query()
    {
        if (socket == null) return;
        try
        {
            // A PTR query for the service type. The answer carries the
            // instance name, which is what discovery needs: the full SyncInfo
            // is then read over HTTP from the address the peer reports.
            var query = BuildQuery($"{ServiceType}.local.", 12);
            socket.SendTo(query, new IPEndPoint(IPAddress.Parse(MdnsAddress), MdnsPort));
        }
        catch (Exception ex)
        {
            Log.Warn($"mDNS query failed: {ex.Message}");
        }
    }

    private async Task ReceiveLoop()
    {
        var buffer = new byte[8192];
        while (socket != null)
        {
            try
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                var received = await socket.ReceiveFromAsync(new ArraySegment<byte>(buffer), SocketFlags.None, from);
                ParseMessage(buffer.AsSpan(0, received.ReceivedBytes), received.RemoteEndPoint);
            }
            catch (Exception ex) when (socket != null)
            {
                Log.Warn($"mDNS receive failed: {ex.Message}");
                await Task.Delay(1000);
            }
            catch
            {
                break;
            }
        }
    }

    private void ParseMessage(ReadOnlySpan<byte> data, EndPoint from)
    {
        try
        {
            var reader = new DnsReader(data);
            reader.ReadUInt16(); // transaction id
            reader.ReadUInt16(); // flags
            var questions = reader.ReadUInt16();
            var answers = reader.ReadUInt16();
            var authority = reader.ReadUInt16();
            var additional = reader.ReadUInt16();

            for (var i = 0; i < questions; i++)
            {
                reader.ReadName();
                reader.ReadUInt16();
                reader.ReadUInt16();
            }

            var txt = new Dictionary<string, string>();
            var seenTxt = false;

            var recordCount = answers + authority + additional;
            for (var i = 0; i < recordCount; i++)
            {
                string name;
                ushort type;
                int rdEnd;
                try
                {
                    name = reader.ReadName();
                    type = reader.ReadUInt16();
                    reader.ReadUInt16(); // class
                    reader.ReadUInt32(); // ttl
                    var rdLength = reader.ReadUInt16();
                    rdEnd = reader.Position + rdLength;
                    if (rdEnd > data.Length) break;
                }
                catch (Exception)
                {
                    // Unreadable record header: nothing further can be trusted.
                    break;
                }

                if (type == 12) // TXT
                {
                    // rdata is a sequence of length-prefixed character-strings.
                    // Some responders also emit a compression pointer here when
                    // the record is split, which is not a length byte: stop at
                    // it rather than reading past the end of the rdata.
                    while (reader.Position < rdEnd)
                    {
                        var len = reader.ReadByte();
                        if (len == 0) continue;
                        if (reader.Position + len > rdEnd) break;
                        var text = reader.ReadString(len);
                        var eq = text.IndexOf('=');
                        if (eq > 0)
                        {
                            txt[text[..eq]] = text[(eq + 1)..];
                        }
                        else if (!string.IsNullOrEmpty(text))
                        {
                            // macOS listeners put the instance name in a bare
                            // string. It identifies the peer well enough to
                            // read its SyncInfo over HTTP.
                            txt["__name__"] = text;
                        }
                    }
                    // Always land exactly on the end of this rdata.
                    reader.Position = rdEnd;
                    seenTxt = true;
                }
                else if (type == 1 && rdEnd - reader.Position == 4) // A record
                {
                    var ip = new IPAddress(reader.ReadBytes(4));
                    txt["__a__" + name] = ip.ToString();
                    reader.Position = rdEnd;
                }
                else
                {
                    // Unknown type: skip its rdata wholesale.
                    reader.Position = rdEnd;
                }

                // A record we could not place means the rest is unreliable.
                if (reader.Position != rdEnd)
                {
                    reader.Position = rdEnd;
                }
            }

            if (!seenTxt) return;

            if (!txt.ContainsKey(SyncTxtRecord.ChunkCountKey))
            {
                // Only the instance name came back over mDNS. Read the full
                // SyncInfo over HTTP from the address the peer answered from,
                // the same path the Swift browser takes when TXT is unavailable.
                if (txt.TryGetValue("__name__", out var instanceName)
                    && from is IPEndPoint remote)
                {
                    QueueFetch(instanceName, remote.Address.ToString());
                }
                return;
            }

            try
            {
                var info = SyncTxtRecord.Parse(txt);
                var host = info.EndpointInfo.PickBestHost();
                var device = new DiscoveredDevice
                {
                    Endpoint = info,
                    ResolvedHost = host,
                    ResolvedPort = info.EndpointInfo.Port
                };

                lock (gate)
                {
                    devices[device.Id] = device;
                }
                Log.Info($"mDNS found {info.EndpointInfo.DeviceName} at {host}:{info.EndpointInfo.Port}");
                DevicesChanged?.Invoke();
            }
            catch (Exception ex)
            {
                // Unrelated LAN devices advertising non-MichaelClip TXT data.
                // Expected noise, not actionable here.
                Log.Debug($"mDNS TXT decode failed: {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            // Non-DNS chatter on the multicast socket: same reasoning as the
            // responder. DEBUG keeps a trail without flooding WARN.
            Log.Debug($"mDNS parse failed: {ex.Message}");
        }
    }

    /// Starts an HTTP sweep for a host unless one is already running or the last
    /// one failed recently. mDNS repeats its PTR query every few seconds; a
    /// wedged peer would otherwise be swept again before the previous sweep
    /// even finished.
    private void QueueFetch(string deviceName, string host)
    {
        lock (fetchGate)
        {
            if (fetching.Contains(host)) return;
            if (failedAt.TryGetValue(host, out var at) &&
                DateTime.UtcNow - at < FailureCooldown)
            {
                return;
            }
            fetching.Add(host);
        }
        _ = FetchOverHttpAsync(deviceName, host);
    }

    /// Reads a peer's SyncInfo over HTTP. mDNS tells us a peer exists and what
    /// it is called; the HTTP route returns the full record including the port
    /// and every address the peer is reachable on.
    private async Task FetchOverHttpAsync(string deviceName, string host)
    {
        SyncInfo? info = null;
        try
        {
            // Standard port and its neighbours when taken, plus the ephemeral
            // window macOS falls back to (49152-49156). Matches the candidate
            // ranges used by BroadcastDiscovery and SubnetScanner so every
            // discovery path probes the same listener ports. A short timeout
            // per port keeps the dead ones from stalling the sweep.
            foreach (var port in PortCandidates())
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(1));
                var candidate = await SyncClient.FetchSyncInfoAsync(host, port, cts.Token);
                if (candidate is null) continue;

                // Accept the record only when it names the instance we asked
                // about; otherwise this is our own server answering.
                if (!string.Equals(candidate.EndpointInfo.DeviceName, deviceName,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                info = candidate;
                break;
            }
            if (info is null)
            {
                // One summary line per sweep instead of eleven per-port
                // warnings, and remember the failure so the next PTR round
                // does not repeat it immediately.
                lock (fetchGate) failedAt[host] = DateTime.UtcNow;
                Log.Info($"mDNS probe {host}: no answer on {PortCandidates().Count()} ports, " +
                         $"cooling down {FailureCooldown.TotalSeconds:0}s");
                return;
            }

            lock (fetchGate) failedAt.Remove(host);

            var device = new DiscoveredDevice
            {
                Endpoint = info,
                ResolvedHost = info.EndpointInfo.PickBestHost() ?? host,
                ResolvedPort = info.EndpointInfo.Port
            };

            lock (gate)
            {
                devices[device.Id] = device;
            }
            // Discovery owns addresses: a peer that reconnected to another
            // network must have its remembered row follow, or every push to it
            // keeps going to the old IP. The inbound push path no longer writes
            // addresses at all, because for a relayed item the id in the payload
            // is the author rather than the machine that connected.
            KnownPeers.UpdateAddress(info.EndpointInfo.DeviceId,
                device.ResolvedHost, device.ResolvedPort, info.AppInfo.AppInstanceId);
            Log.Info($"mDNS found {info.EndpointInfo.DeviceName} at {device.ResolvedHost}:{device.ResolvedPort}");
            DevicesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            lock (fetchGate) failedAt[host] = DateTime.UtcNow;
            Log.Warn($"syncInfo fetch for {deviceName} failed: {ex.Message}");
        }
        finally
        {
            lock (fetchGate) fetching.Remove(host);
        }
    }

    public List<DiscoveredDevice> Devices
    {
        get
        {
            lock (gate) return devices.Values.ToList();
        }
    }

    /// Files a device found by SubnetScanner under the same map mDNS uses, so
    /// the device list needs no second source. Scanned entries expire like
    /// mDNS ones: a host that stops answering drops off after a few minutes.
    public void MergeScanned(DiscoveredDevice device)
    {
        lock (gate)
        {
            devices[device.Id] = device;
            scannedAt[device.Id] = DateTime.UtcNow;
        }
        DevicesChanged?.Invoke();
    }

    /// Drops scanned entries that have not been re-confirmed recently.
    public void ExpireScanned()
    {
        var cutoff = DateTime.UtcNow - TimeSpan.FromMinutes(5);
        var removed = false;
        lock (gate)
        {
            foreach (var (id, seen) in scannedAt.ToList())
            {
                if (seen < cutoff && devices.Remove(id))
                {
                    scannedAt.Remove(id);
                    removed = true;
                }
            }
        }
        if (removed) DevicesChanged?.Invoke();
    }

    /// Builds a standard mDNS PTR question.
    private static byte[] BuildQuery(string name, ushort type)
    {
        var ms = new MemoryStream();
        void W16(ushort v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }

        W16(0);                          // transaction id
        W16(0x0000);                     // flags: standard query
        W16(1);                          // questions
        W16(0); W16(0); W16(0);          // answer / authority / additional

        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            ms.WriteByte((byte)label.Length);
            ms.Write(Encoding.UTF8.GetBytes(label));
        }
        ms.WriteByte(0);                 // root label

        W16(type);
        W16(0x8001);                     // unicast-response, IN
        return ms.ToArray();
    }

    public void Stop()
    {
        timer?.Stop();
        timer?.Dispose();
        timer = null;
        try { socket?.Close(); } catch { /* ignore */ }
        socket = null;
        lock (gate) devices.Clear();
    }

    public void Dispose() => Stop();

    /// Returns the ports every platform may bind its sync HTTP server to:
    /// the preferred port, neighbours when it is taken, and the macOS
    /// ephemeral window (49152-49156). Matches BroadcastDiscovery and
    /// SubnetScanner so all discovery paths probe the same listener ports.
    private static IEnumerable<int> PortCandidates()
    {
        yield return PreferredSyncPort;
        for (var p = PreferredSyncPort + 1; p <= PreferredSyncPort + 4; p++)
        {
            yield return p;
        }
        yield return PreferredSyncPort + 5;
        for (var p = 49152; p <= 49156; p++)
        {
            yield return p;
        }
    }
}

// MARK: - Minimal DNS message reader
// Handles the subset needed for mDNS: name decompression is not required for
// the responses these peers send, because they use no compression pointers in
// the TXT record we care about.

internal ref struct DnsReader
{
    private readonly ReadOnlySpan<byte> data;

    public DnsReader(ReadOnlySpan<byte> data) => this.data = data;

    public int Position { get; set; }

    public byte ReadByte()
    {
        if (Position >= data.Length) throw new EndOfStreamException();
        return data[Position++];
    }

    public ushort ReadUInt16()
    {
        var hi = ReadByte();
        var lo = ReadByte();
        return (ushort)((hi << 8) | lo);
    }

    public uint ReadUInt32()
    {
        var a = (uint)ReadUInt16() << 16;
        return a | ReadUInt16();
    }

    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        if (Position + count > data.Length) throw new EndOfStreamException();
        var span = data.Slice(Position, count);
        Position += count;
        return span;
    }

    public string ReadString(int count) => Encoding.UTF8.GetString(ReadBytes(count));

    /// Reads a DNS name, following compression pointers.
    ///
    /// Two positions are tracked: `cursor` walks the labels (jumping through
    /// pointers), while `end` records how far the name extends in the message
    /// itself. A compression pointer is always the final element of a name, so
    /// once one is followed, `end` is fixed and must not be touched again by
    /// the root label of the name being pointed at.
    public string ReadName()
    {
        var labels = new List<string>();
        var cursor = Position;
        var end = Position;
        var followedPointer = false;
        var jumps = 0;

        while (cursor < data.Length && jumps++ < 64)
        {
            var len = data[cursor];

            if (len == 0)
            {
                if (!followedPointer)
                {
                    end = cursor + 1;
                }
                break;
            }

            if ((len & 0xC0) == 0xC0)
            {
                if (cursor + 1 >= data.Length) break;
                var target = ((len & 0x3F) << 8) | data[cursor + 1];
                // A pointer must aim at an earlier offset that holds a name.
                // macOS listeners emit pointers into record rdata, which no
                // parser can resolve; treating those as names desynchronises
                // every following record.
                if (target >= cursor)
                {
                    break;
                }
                end = cursor + 2;
                followedPointer = true;
                cursor = target;
                continue;
            }

            cursor++;
            if (cursor + len > data.Length) break;
            labels.Add(Encoding.UTF8.GetString(data.Slice(cursor, len)));
            cursor += len;
            if (!followedPointer)
            {
                end = cursor;
            }
        }

        Position = end;
        return string.Join('.', labels);
    }
}
