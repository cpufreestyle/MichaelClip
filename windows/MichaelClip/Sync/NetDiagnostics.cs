using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace MichaelClip.Sync;

// MARK: - On-demand network diagnosis
// "The other machine doesn't show up" has four very different causes, and from
// the device list they all look the same: nothing is listed. This probes one
// address and reports what actually happened per port, so the answer is a fact
// instead of a guess:
//
//   dropped  — the SYN was ignored. Usually a firewall, or macOS refusing LAN
//              connections because the app lacks "Local Network" permission.
//   closed   — RST came back. Nothing is listening; the app is not running.
//   other    — TCP opened but no HTTP. Some other service owns the port.
//   mc       — /sync/syncInfo answered: that is MichaelClip, on that port.
//
// Only a plain TCP connect plus one HTTP GET per port, so it is safe to run
// against a production machine.

public static class NetDiagnostics
{
    /// Ports every MichaelClip build may bind: the probe port, its fallbacks,
    /// and the ephemeral window macOS drops to when 13129 is taken.
    public static readonly int[] Ports =
    {
        13129, 13130, 13131, 13132, 13133, 13134,
        49152, 49153, 49154, 49155, 49156
    };

    /// Ports that belong to unrelated services, used as controls only: if these
    /// answer while ours do not, the network path is fine. Deliberately NOT in
    /// the 49152-49156 range — that is a MichaelClip fallback port on macOS, so
    /// using it as a control would contradict our own candidate list.
    private static readonly int[] ControlPorts = { 7000, 445 };

    public enum PortState
    {
        /// MichaelClip answered /sync/syncInfo.
        MichaelClip,
        /// TCP accepted, but the port does not speak the sync protocol.
        OtherService,
        /// Connection refused (RST): nothing listening.
        Closed,
        /// No answer at all: filtered, or the host is down.
        Dropped
    }

    public sealed record PortProbe(int Port, PortState State, string Detail);

    /// ICMP echo in milliseconds, or -1 when it did not answer. A blocked ping
    /// is common and does not mean the host is down, so callers must not treat
    /// -1 as "offline" on its own.
    public static async Task<int> PingAsync(string host, int timeoutMs = 1200)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(host, timeoutMs);
            return reply.Status == IPStatus.Success ? (int)reply.RoundtripTime : -1;
        }
        catch
        {
            return -1;
        }
    }

    /// Plain TCP reachability, no HTTP round trip. Used for control ports, whose
    /// protocol we do not speak and only care about being open or not.
    private static async Task<bool> ProbeTcpAsync(string host, int port, int connectMs)
    {
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(connectMs);
        try
        {
            await tcp.ConnectAsync(host, port, cts.Token);
            return tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<PortProbe> ProbeAsync(
        string host, int port, int connectMs = 1500, int httpMs = 2500)
    {
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(connectMs);
        try
        {
            await tcp.ConnectAsync(host, port, cts.Token);
        }
        catch (Exception) when (cts.IsCancellationRequested)
        {
            // No RST, no SYN-ACK: something is dropping the packets.
            return new PortProbe(port, PortState.Dropped,
                "无响应：SYN 被丢弃（防火墙 / macOS「本地网络」权限）");
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return new PortProbe(port, PortState.Closed, "连接被拒绝：该端口没有程序监听");
        }
        catch (Exception ex)
        {
            return new PortProbe(port, PortState.Dropped, $"无响应（{ex.GetType().Name}）");
        }

        // The port is open. Ask it whether it is MichaelClip.
        try
        {
            using var handler = new SocketsHttpHandler { UseProxy = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(httpMs) };
            using var resp = await http.GetAsync($"http://{host}:{port}/sync/syncInfo");
            var body = await resp.Content.ReadAsStringAsync();
            if (resp.IsSuccessStatusCode &&
                body.Contains("endpointInfo", StringComparison.OrdinalIgnoreCase))
            {
                return new PortProbe(port, PortState.MichaelClip, "MichaelClip 同步服务（/sync/syncInfo 正常）");
            }
            return new PortProbe(port, PortState.OtherService,
                $"端口开放但不是 MichaelClip（HTTP {(int)resp.StatusCode}）");
        }
        catch (Exception)
        {
            // Accepted the connection but never answered. On the ephemeral
            // fallback ports this is the signature of a wedged listener: the
            // kernel completes the handshake from the backlog while the app no
            // longer reads. That is a known Mac-side failure mode, so say so
            // instead of blaming "some other service".
            return new PortProbe(port, PortState.OtherService,
                port >= 49152
                    ? "端口开着但不应答 HTTP —— 对方可能回退到这个端口且监听已卡死（重启对方应用可恢复）"
                    : "端口开放但不应答 HTTP（被其他系统服务占用）");
        }
    }

    /// Human-readable report for one address. `progress` is called with each
    /// finished line so the UI can stream results instead of freezing.
    public static async Task<string> ReportAsync(string host, Action<string>? progress = null)
    {
        var sb = new StringBuilder();
        void Line(string text)
        {
            sb.AppendLine(text);
            progress?.Invoke(text);
        }

        Line($"目标 {host}");
        var pingMs = await PingAsync(host);
        Line(pingMs >= 0
            ? $"  ICMP  : {pingMs} ms（主机在线）"
            : "  ICMP  : 无响应（可能禁 ping，不代表离线）");

        var results = new List<PortProbe>();
        foreach (var port in Ports)
        {
            var p = await ProbeAsync(host, port);
            results.Add(p);
            Line($"  {port,-6}: {p.Detail}");
        }

        // Control probes. These belong to other services (AirPlay, and the
        // macOS ephemeral range). If they answer while every sync port is
        // dropped, the network path is fine and something is filtering *our*
        // app specifically — a very different fix from "the app is not
        // running", which is what "not found" usually gets blamed on.
        var controlOpen = 0;
        foreach (var control in ControlPorts)
        {
            var probe = await ProbeTcpAsync(host, control, 900);
            if (probe) controlOpen++;
        }
        if (controlOpen > 0)
        {
            Line($"  对照端口: {controlOpen}/{ControlPorts.Length} 个可连（说明网络到该主机是通的）");
        }

        var mc = results.FirstOrDefault(r => r.State == PortState.MichaelClip);
        var dropped = results.Count(r => r.State == PortState.Dropped);
        var refused = results.Count(r => r.State == PortState.Closed);
        var otherOnly = results.Count(r => r.State == PortState.OtherService);

        Line("");
        if (mc != null)
        {
            // The old wording said "if it is not in the device list, discovery
            // did not work", which confused people whose device was already
            // listed: the diagnosis has no idea what the UI currently shows.
            // Look at the same sources the device list uses instead.
            var discovered = MdnsBrowser.Shared.Devices.Any(d =>
                d.ResolvedHost == host || d.ResolvedPort > 0 &&
                d.Endpoint.EndpointInfo.HostInfoList.Any(h => h.HostAddress == host));
            var paired = KnownPeers.All.Any(p => p.Host == host);
            if (discovered || paired)
            {
                var where = discovered && paired ? "已发现列表和已配对设备"
                    : discovered ? "已发现列表" : "已配对设备";
                Line($"结论：找到 MichaelClip，端口 {mc.Port}，该地址已在{where}中。"
                   + "直接点「配对」或「发送剪贴板」即可。");
            }
            else
            {
                Line($"结论：找到 MichaelClip，端口 {mc.Port}，但它还没出现在设备列表里。"
                   + "点刷新重试；若仍不出现，可在配对框输入本机配对码完成配对后直接推送。");
            }
        }
        else if (otherOnly > 0)
        {
            // A port in our own candidate range accepted TCP but stayed
            // silent. Do not dismiss that as "some other service": on macOS
            // the fallback port is exactly where a wedged listener shows up —
            // the kernel completes the handshake from the backlog while the app
            // no longer reads. Check this before the firewall branch, because
            // both can look like "our ports do not answer".
            var silent = results.First(r => r.State == PortState.OtherService);
            Line($"结论：{silent.Port} 端口开着但不回应 —— 对方应用很可能在运行、只是监听卡死了"
               + "（Mac 端已知问题）。先在对方 ⌘Q 完全退出再启动。");
            Line($"     在对方终端跑 `lsof -nP -iTCP:{silent.Port} -sTCP:LISTEN`："
               + "有输出就确认是它绑在这个端口。");
        }
        else if (dropped > 0 && controlOpen > 0)
        {
            // The important case: the host answers on unrelated ports, so it is
            // up and the network is fine — only this app's ports vanish. Do not
            // send the user off to "check whether the app is running" when the
            // evidence points at per-app filtering.
            Line($"结论：主机在线、其他服务正常（对照端口 {controlOpen}/{ControlPorts.Length} 可连），"
               + $"但 MichaelClip 的 {dropped} 个端口全部被丢弃 —— "
               + "这不是「应用没启动」（那样会直接拒绝），而是对方针对本应用拦截了入站连接。");
            Line("");
            Line("按这个顺序改（macOS 15+）：");
            Line("  A) 系统设置 → 隐私与安全性 → 本地网络 → 打开 MichaelClip；");
            Line("  B) 系统设置 → 网络 → 防火墙 → 选项 → MichaelClip 设为「允许传入连接」；");
            Line("  C) 改完 ⌘Q 完全退出应用再启动（只关窗口不算）；");
            Line("  D) 对方在终端跑 `lsof -nP -iTCP:13129 -sTCP:LISTEN` —— 有输出说明在监听，"
               + "那就只剩防火墙/权限这一层。");
        }
        else if (dropped > 0 && refused == 0)
        {
            Line("结论：主机在线（ICMP 通），但所有同步端口都被丢弃 —— 典型的防火墙或"
               + " macOS「本地网络」权限拦截。请在对方系统设置里放行后再试。");
        }
        else
        {
            Line("结论：端口被拒绝，对方没有运行 MichaelClip（或绑在了别的端口）。");
        }

        if (dropped > 0 && controlOpen == 0)
        {
            Line("");
            Line("被丢弃时的排查顺序：");
            Line("  1) 对方是否真的在运行 MichaelClip（不是只装了）；");
            Line("  2) macOS 15+：系统设置 → 隐私与安全性 → 本地网络 → 允许 MichaelClip；");
            Line("     改完必须完全退出应用再启动；");
            Line("  3) 对方系统防火墙是否阻止传入连接；");
            Line("  4) 路由器是否开启了 AP 隔离 / 客户端隔离。");
        }

        return sb.ToString();
    }

    /// Diagnose several addresses (known peers plus an explicit one), merging
    /// duplicate runs so the user does not wait twice for the same host.
    public static async Task<string> ReportManyAsync(IEnumerable<string> hosts, Action<string>? progress = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        foreach (var host in hosts)
        {
            var trimmed = host?.Trim();
            if (string.IsNullOrEmpty(trimmed) || !seen.Add(trimmed)) continue;
            if (sb.Length > 0) sb.AppendLine();
            sb.Append(await ReportAsync(trimmed, progress));
        }
        return sb.ToString();
    }

    /// True when `host` at least answers ICMP or opens one of our ports.
    public static async Task<bool> LooksAliveAsync(string host)
    {
        if (await PingAsync(host, 800) >= 0) return true;
        foreach (var port in Ports)
        {
            var p = await ProbeAsync(host, port, 500, 400);
            if (p.State is PortState.MichaelClip or PortState.OtherService) return true;
        }
        return false;
    }

    /// Finds the port a peer actually serves the sync protocol on, or 0 when
    /// none answers. Lets the user pair by typing an address instead of
    /// waiting for discovery to list the device.
    public static async Task<int> FindSyncPortAsync(string host)
    {
        foreach (var port in Ports)
        {
            var probe = await ProbeAsync(host, port, 900, 1500);
            if (probe.State == PortState.MichaelClip) return port;
        }
        return 0;
    }

    /// Quick wall-clock helper for the UI ("2.4 s").
    public static async Task<(string Report, long ElapsedMs)> TimedReportAsync(
        IEnumerable<string> hosts, Action<string>? progress = null)
    {
        var sw = Stopwatch.StartNew();
        var report = await ReportManyAsync(hosts, progress);
        sw.Stop();
        return (report, sw.ElapsedMilliseconds);
    }
}
