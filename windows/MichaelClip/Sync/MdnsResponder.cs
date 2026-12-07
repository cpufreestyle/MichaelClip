using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - mDNS responder
// Discovery over mDNS is half a protocol: a peer finds us either by sending a
// PTR query for the service type, or by reading our TXT record. MdnsBrowser
// only sends those queries itself; nothing registered
// _crosspasteService._tcp on Windows, so the Mac's dns-sd listing showed no
// Windows peer at all and pairing had nothing to target.
//
// The macOS and Android ports publish a real service record through the OS.
// This reproduces the same effect by answering the two queries a discovery
// mechanism actually sends: PTR for the service type, and TXT/ANY for our
// instance name. Answers go back to 224.0.0.251:5353 the way mDNS requires.

public sealed class MdnsResponder : IDisposable
{
    private static readonly Lazy<MdnsResponder> Lazy = new(() => new MdnsResponder());
    public static MdnsResponder Shared => Lazy.Value;

    private const string ServiceType = "_crosspasteService._tcp";
    private const string Domain = "local.";
    private const string MdnsAddress = "224.0.0.251";
    private const int MdnsPort = 5353;

    private Socket? socket;
    private System.Threading.CancellationTokenSource? cts;
    private readonly object gate = new();
    private DateTime lastAnnounceUtc = DateTime.MinValue;

    public bool IsRunning { get; private set; }

    /// The instance name we answer as. mDNS instance names must be unique on
    /// the network, so two machines sharing a hostname would collide and one
    /// of them would be undiscoverable.
    private static string InstanceName => DeviceIdentity.DeviceName.Replace(" ", "-");

    public void Start()
    {
        if (IsRunning) return;
        cts = new System.Threading.CancellationTokenSource();

        try
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            // ReuseAddress lets this coexist with the OS mDNS responder that
            // already owns 5353 instead of failing to bind against it.
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));

            foreach (var ip in NetworkInfo.LocalHostInfoList().Select(h => h.HostAddress))
            {
                try
                {
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                        new MulticastOption(IPAddress.Parse(MdnsAddress), IPAddress.Parse(ip)));
                }
                catch (Exception ex)
                {
                    Log.Warn($"mDNS responder join on {ip} failed: {ex.Message}");
                }
            }

            socket.MulticastLoopback = false;
            IsRunning = true;
            Log.Info("mDNS responder started");
        }
        catch (Exception ex)
        {
            // 5353 held by something that does not share the socket: peers can
            // still reach us through the UDP broadcast fallback.
            Log.Warn($"mDNS responder bind failed: {ex.Message}");
            IsRunning = false;
            try { socket?.Close(); } catch { /* ignore */ }
            socket = null;
            return;
        }

        _ = ReceiveLoop(cts.Token);
    }

    public void Stop()
    {
        cts?.Cancel();
        try { socket?.Close(); } catch { /* ignore */ }
        socket = null;
        IsRunning = false;
    }

    public void Dispose() => Stop();

    private async Task ReceiveLoop(System.Threading.CancellationToken token)
    {
        var buffer = new byte[4096];
        var from = new IPEndPoint(IPAddress.Any, 0);

        while (!token.IsCancellationRequested && socket != null)
        {
            try
            {
                var received = await socket.ReceiveFromAsync(
                    new ArraySegment<byte>(buffer), SocketFlags.None, from);
                ParseQuery(buffer.AsSpan(0, received.ReceivedBytes));
            }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) when (socket != null)
            {
                Log.Warn($"mDNS responder receive failed: {ex.Message}");
                await Task.Delay(500, token);
            }
            catch { break; }
        }
    }

    /// Reads the question section and reports which of our records a query is
    /// asking about. Returns (false, false) for responses, malformed messages,
    /// and queries about other services: answering those would inject our
    /// record into someone else's lookup.
    internal static (bool ptr, bool instance) Classify(ReadOnlySpan<byte> data)
    {
        var reader = new DnsReader(data);
        reader.ReadUInt16();                     // transaction id
        var flags = reader.ReadUInt16();
        if ((flags & 0x8000) != 0) return (false, false);  // a response, not a query
        var questions = reader.ReadUInt16();
        reader.ReadUInt16();                     // answer count
        reader.ReadUInt16();                     // authority count
        reader.ReadUInt16();                     // additional count

        var wantsPtr = false;
        var wantsInstance = false;

        for (var i = 0; i < questions; i++)
        {
            var name = reader.ReadName();
            var type = reader.ReadUInt16();
            reader.ReadUInt16();                 // class
            // QTYPE carries the type in the low byte; the QU bit belongs to
            // QCLASS, which is the field just skipped. Mask so a stray high
            // bit never turns PTR into something else.
            var qtype = (int)(type & 0x00FF);

            if (string.Equals(name, ServiceType + "." + Domain.TrimEnd('.'), StringComparison.OrdinalIgnoreCase))
            {
                if (qtype is 12 or 255) wantsPtr = true;      // PTR, or ANY
            }
            else if (string.Equals(name, InstanceName + "." + ServiceType + "." + Domain.TrimEnd('.'),
                       StringComparison.OrdinalIgnoreCase))
            {
                if (qtype is 16 or 255) wantsInstance = true; // TXT, or ANY
            }
        }

        return (wantsPtr, wantsInstance);
    }

    private void ParseQuery(ReadOnlySpan<byte> data)
    {
        try
        {
            var (wantsPtr, wantsInstance) = Classify(data);
            if (wantsPtr || wantsInstance) Answer(wantsPtr, wantsInstance);
        }
        catch (Exception ex)
        {
            // The LAN is full of non-mDNS chatter (LLMNR probes, unrelated
            // devices) that a DNS parser cannot read. That is normal noise, not
            // a fault in the responder, so keep it at DEBUG to avoid flooding
            // WARN every few seconds while still leaving a diagnostic trail.
            Log.Debug($"mDNS responder parse failed: {ex.Message}");
        }
    }

    private void Answer(bool ptr, bool instance)
    {
        var sock = socket;
        if (sock == null) return;

        // mDNS rate limit. Without it a chatty peer can make us flood the
        // network with a response per query.
        lock (gate)
        {
            var now = DateTime.UtcNow;
            if ((now - lastAnnounceUtc).TotalSeconds < 1) return;
            lastAnnounceUtc = now;
        }

        var info = SyncInfo.Local(SyncServer.Shared.Port);
        var txt = SyncTxtRecord.Build(info);
        var fqdn = InstanceName + "." + ServiceType + "." + Domain;

        var msg = new MemoryStream();
        void W16(ushort v) { msg.WriteByte((byte)(v >> 8)); msg.WriteByte((byte)v); }
        void Name(string n)
        {
            foreach (var label in n.TrimEnd('.').Split('.'))
            {
                msg.WriteByte((byte)label.Length);
                msg.Write(Encoding.UTF8.GetBytes(label));
            }
            msg.WriteByte(0);
        }

        var answers = new List<byte[]>();

        if (ptr)
        {
            // PTR <service type> -> <instance>.<service type>.local.
            var a = new MemoryStream();
            Name(ServiceType + "." + Domain);
            W16(12); W16(0x8001); W16(120); W16(0);
            Name(fqdn);
            answers.Add(a.ToArray());
        }

        if (instance)
        {
            // TXT at the instance name, carrying the chunked SyncInfo.
            var a = new MemoryStream();
            Name(fqdn);
            W16(16); W16(0x8001); W16(120);
            var txtRdata = BuildTxtRdata(txt);
            W16((ushort)txtRdata.Length);
            a.Write(txtRdata);
            answers.Add(a.ToArray());
        }

        if (answers.Count == 0) return;

        var header = new MemoryStream();
        W16(0);                          // transaction id
        W16(0x8400);                     // response, authoritative
        W16(0); W16((ushort)answers.Count); W16(0); W16(0);  // counts
        header.Write(msg.ToArray());
        foreach (var a in answers) header.Write(a);

        try
        {
            sock.SendTo(header.ToArray(), new IPEndPoint(IPAddress.Parse(MdnsAddress), MdnsPort));
        }
        catch (Exception ex)
        {
            Log.Warn($"mDNS responder send failed: {ex.Message}");
        }
    }

    /// TXT rdata is a run of length-prefixed character-strings.
    private static byte[] BuildTxtRdata(Dictionary<string, string> record)
    {
        var ms = new MemoryStream();
        foreach (var (k, v) in record)
        {
            var bytes = Encoding.UTF8.GetBytes(k + "=" + v);
            var take = Math.Min(bytes.Length, 255);
            ms.WriteByte((byte)take);
            ms.Write(bytes, 0, take);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Decodes a response back out of bytes, so a test can assert on the wire
    /// format instead of on the construction code. Reads the answer section
    /// with the same DnsReader the browser uses.
    /// </summary>
    internal static (int recordCount, (ushort type, string name) first,
        (ushort type, string name) second, string ptrTarget,
        Dictionary<string, string> txt) ParseResponse(byte[] message)
    {
        var reader = new DnsReader(message);
        reader.ReadUInt16();                     // transaction id
        reader.ReadUInt16();                     // flags
        reader.ReadUInt16();                     // questions
        var answers = reader.ReadUInt16();
        reader.ReadUInt16();                     // authority
        reader.ReadUInt16();                     // additional

        (ushort type, string name) first = default, second = default;
        var ptrTarget = "";
        var txt = new Dictionary<string, string>();

        for (var i = 0; i < answers; i++)
        {
            var name = reader.ReadName();
            var type = reader.ReadUInt16();
            reader.ReadUInt16();                 // class
            reader.ReadUInt32();                 // ttl
            var rdLength = reader.ReadUInt16();
            var rdEnd = reader.Position + rdLength;

            if (i == 0) first = (type, name);
            else if (i == 1) second = (type, name);

            if (type == 12)
            {
                ptrTarget = reader.ReadName();
            }
            else if (type == 16)
            {
                while (reader.Position < rdEnd)
                {
                    var len = reader.ReadByte();
                    if (len == 0) continue;
                    if (reader.Position + len > rdEnd) break;
                    var text = reader.ReadString(len);
                    var eq = text.IndexOf('=');
                    if (eq > 0) txt[text[..eq]] = text[(eq + 1)..];
                }
            }

            if (reader.Position != rdEnd) reader.Position = rdEnd;
        }

        return (answers, first, second, ptrTarget, txt);
    }
}
