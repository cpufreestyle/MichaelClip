using System.IO;
using System.Net;
using System.Net.Sockets;
using MichaelClip.Sync;

// Verifies the on-demand network diagnosis: that it tells the four failure
// modes apart instead of lumping them into "not found". Everything here is
// local, so the test is deterministic and runs offline.
SettingsStore.OverrideDirectory = Path.Combine(Path.GetTempPath(), "michaelclip-test-" + Guid.NewGuid().ToString("N")[..8]);

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// 1. A real MichaelClip server must be recognised as such.
var server = SyncServer.Shared;
server.PortOverride = TestPort.Free();
server.LoopbackOnly = true;   // never race the running app for 13129
server.Start();
if (server.Port == 0) { Console.WriteLine("FAIL server did not start"); return 1; }
Console.WriteLine($"     local server on {server.Port}");

var live = await NetDiagnostics.ProbeAsync("127.0.0.1", server.Port);
Check("live server classified as MichaelClip", live.State == NetDiagnostics.PortState.MichaelClip);
Console.WriteLine($"     {live.Port}: {live.Detail}");

// 2. A port with nothing behind it must not be reported as MichaelClip.
//    Refused (RST) and dropped (filtered) are both "nothing to talk to"; which
//    one appears is up to the host's firewall — this machine's endpoint agent
//    turns even loopback refusals into timeouts, so accept either and only
//    assert the classification is not a false positive.
var free = FreePort();
var closed = await NetDiagnostics.ProbeAsync("127.0.0.1", free, connectMs: 800);
Check("unused port is not mistaken for MichaelClip",
    closed.State is NetDiagnostics.PortState.Closed or NetDiagnostics.PortState.Dropped);
Check("unused port carries a readable reason", closed.Detail.Length > 0);
Console.WriteLine($"     {free}: {closed.State} — {closed.Detail}");

// 3. A port that accepts TCP but speaks something else (not HTTP) must not be
//    mistaken for MichaelClip. A raw listener that never answers stands in.
var rawListener = new TcpListener(IPAddress.Loopback, 0);
rawListener.Start();
var rawPort = ((IPEndPoint)rawListener.LocalEndpoint).Port;
var swallow = Task.Run(async () =>
{
    try
    {
        using var client = await rawListener.AcceptTcpClientAsync();
        // Accept and stay silent: an open port that is not our protocol.
        await Task.Delay(1200);
    }
    catch { /* listener disposed */ }
});
var other = await NetDiagnostics.ProbeAsync("127.0.0.1", rawPort, connectMs: 800, httpMs: 700);
Check("non-HTTP listener classified as OtherService",
    other.State == NetDiagnostics.PortState.OtherService);
Console.WriteLine($"     {rawPort}: {other.Detail}");
rawListener.Stop();

// 4. Ping helper must not throw for a reserved/invalid host; it reports -1.
var badPing = await NetDiagnostics.PingAsync("192.0.2.1", 500);
Check("ping to a blackhole returns -1 instead of throwing", badPing == -1);

// 5. Full report contains a verdict line.
var report = await NetDiagnostics.ReportAsync("127.0.0.1");
Check("report has a verdict", report.Contains("结论"));
Check("report lists every port", NetDiagnostics.Ports.All(p => report.Contains(p.ToString())));

server.Stop();
await swallow;

// Optional live target: MC_DIAG_HOST=1.2.3.4 prints a full report so the
// diagnosis can be run from a terminal without opening the app. Read-only
// (TCP connect + GET); it never writes to the peer.
var liveHost = Environment.GetEnvironmentVariable("MC_DIAG_HOST");
if (!string.IsNullOrWhiteSpace(liveHost))
{
    Console.WriteLine($"\n--- live report for {liveHost} ---");
    // No progress callback here: the report is printed once, in full.
    Console.WriteLine(await NetDiagnostics.ReportAsync(liveHost));
}

Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;

static int FreePort()
{
    var l = new TcpListener(IPAddress.Loopback, 0);
    l.Start();
    var p = ((IPEndPoint)l.LocalEndpoint).Port;
    l.Stop();
    return p;
}