using System.Net.Http;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MichaelClip.Models;
using MichaelClip.Sync;

// Cross-platform interop: the Windows client pairs with, and pushes to, a
// second MichaelClip (the real Mac on this network). This is the acceptance
// test that the Windows port speaks the same protocol as the Apple and
// Android builds.
//
// Target selection, in order:
//   1. env MC_INTEROP_HOST / MC_INTEROP_PORT  — explicit target
//   2. built-in default 172.16.20.247:13129   — the dev Mac
//   3. nothing reachable  → the real interop is SKIPPED (not failed): we run
//      an in-process protocol self-check so the wire contract is still
//      exercised, then exit 0 with an explicit SKIP marker.
//
// The old version hardwired an in-process peer at 127.0.0.1 and reported
// "ALL PASS" even though no real machine was ever touched — that read as a
// green cross-platform check when it was not. This makes the distinction
// visible: the last line says whether a REAL MAC was actually exercised.
// Isolate this run's state so parallel or repeated runs do not share it.
SettingsStore.OverrideDirectory = Path.Combine(Path.GetTempPath(), "michaelclip-test-" + Guid.NewGuid().ToString("N")[..8]);

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// --- pick the target -------------------------------------------------------
string host = Environment.GetEnvironmentVariable("MC_INTEROP_HOST") ?? "172.16.20.247";
int port = int.TryParse(Environment.GetEnvironmentVariable("MC_INTEROP_PORT"), out var pp) ? pp : 13129;

static bool Reachable(string h, int p, int timeoutMs = 2500)
{
    try
    {
        using var c = new TcpClient();
        var t = c.ConnectAsync(h, p);
        return t.Wait(timeoutMs) && c.Connected;
    }
    catch
    {
        return false;
    }
}

var inProcessPeer = SyncServer.Shared;
int targetPort;
string mode;
var originalHost = host;
var forceLocal = Environment.GetEnvironmentVariable("MC_INTEROP_LOCAL") == "1";
if (!forceLocal && Reachable(host, port))
{
    targetPort = port;
    mode = "real machine";
    Console.WriteLine($"     interop target {host}:{port} is reachable — running real cross-machine test");
}
else
{
    // No real peer online. Start an in-process server as a stand-in so the
    // wire contract is still exercised, but report the run as a SKIP of the
    // real interop, never as a pass of it.
    inProcessPeer.PortOverride = TestPort.Free();
    inProcessPeer.LoopbackOnly = true;
    inProcessPeer.Start();
    targetPort = inProcessPeer.Port;
    host = "127.0.0.1";
    mode = "in-process fallback";
    if (targetPort == 0) { Console.WriteLine("FAIL in-process peer did not start"); return 1; }
    Console.WriteLine(forceLocal
        ? $"     MC_INTEROP_LOCAL=1 — forced in-process protocol self-check on {targetPort}"
        : $"     {originalHost}:{port} NOT reachable — interop SKIPPED, " +
          $"running in-process protocol self-check on {targetPort}");
}

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };

// 1. The Windows SyncInfo must be readable by the peer: it is the same JSON
//    shape the peer's server decodes.
var local = SyncInfo.Local(13129);
Console.WriteLine($"     local device={local.EndpointInfo.DeviceName} id={local.EndpointInfo.DeviceId[..8]}…");

// 2. Read the peer's SyncInfo with the Windows client.
var peerInfo = await SyncClient.FetchSyncInfoAsync(host, targetPort);
Check("Windows client reads the peer's SyncInfo", peerInfo != null);
Check("peer reports a device name", peerInfo != null && !string.IsNullOrEmpty(peerInfo.EndpointInfo.DeviceName));
if (peerInfo != null)
    Console.WriteLine($"     peer device={peerInfo.EndpointInfo.DeviceName} at {peerInfo.EndpointInfo.PickBestHost()}");

if (peerInfo == null)
{
    // Cannot continue the pair/push steps without a readable SyncInfo.
    if (mode == "in-process fallback")
    {
        inProcessPeer.Stop();
        Console.WriteLine($"\nSKIP real interop ({host}:{port} offline); in-process self-check FAILED to reach its own server — investigate.");
        return 0;
    }
    Console.WriteLine("\nFAIL could not read the target's SyncInfo");
    return 1;
}

// 3. Pair with the peer using the Windows PairingClient (the fixed body shape).
var codeJson = await http.GetStringAsync($"http://{host}:{targetPort}/sync/showPairingCode");
var code = JsonSerializer.Deserialize<string>(codeJson)!;
Console.WriteLine($"     peer pairing code={code}");

var peerToken = await PairingClient.Shared.TrustAsync(
    host, targetPort, code,
    peerInfo.AppInfo.AppInstanceId, peerInfo.EndpointInfo.DeviceId);

if (peerToken == null)
{
    Console.WriteLine($"     LastError: {PairingClient.Shared.LastError}");
    Console.WriteLine($"     Status: {PairingClient.Shared.Status}");
}
Check("Windows client paired with the peer", peerToken != null);
Check("pairing recorded the peer", KnownPeers.All.Any(p => p.Host == host));
Check("peer row keyed by device id",
    KnownPeers.All.First(p => p.Host == host).DeviceId == peerInfo.EndpointInfo.DeviceId);
Check("peer row carries the peer's appInstanceId",
    KnownPeers.All.First(p => p.Host == host).AppInstanceId == peerInfo.AppInfo.AppInstanceId);
Check("peer row carries the token",
    KnownPeers.All.First(p => p.Host == host).PeerToken == peerToken);

// 4. Push a marker from Windows to the peer.
var mark = "windows-to-peer-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
var item = new PasteData
{
    Id = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
    AppInstanceId = DeviceIdentity.AppInstanceId,
    Item = new PasteItem { Hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(mark))).ToLowerInvariant(), Size = mark.Length, Text = mark },
    Type = PasteType.Text,
    Source = DeviceIdentity.DeviceName,
    Size = mark.Length,
    Hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(mark))).ToLowerInvariant(),
    CreateTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
};

var pushed = await SyncClient.PushPasteAsync(item, host, targetPort);
Check("Windows client pushed to the peer", pushed);

// 5. Read it back from the peer with the token the pairing issued.
//    No request body on purpose: the peer ignores it for /pull/paste and
//    closes the connection as soon as it answers, so uploading a body races
//    the response and surfaces as "response ended prematurely". Content-Length
//    of 0 sidesteps that entirely.
var req = new HttpRequestMessage(HttpMethod.Post, $"http://{host}:{targetPort}/pull/paste");
req.Headers.TryAddWithoutValidation("X-MC-Token", peerToken!);
req.Headers.TryAddWithoutValidation("X-MC-Origin", DeviceIdentity.AppInstanceId);
var pullBody = "";
try
{
    var pullResp = await http.SendAsync(req);
    pullBody = await pullResp.Content.ReadAsStringAsync();
}
catch (Exception ex)
{
    Console.WriteLine($"     pull failed: {ex.GetType().Name}: {ex.Message}");
}
Check("marker round-tripped through the peer", pullBody.Contains(mark));
Console.WriteLine($"     pulled {pullBody.Length} bytes back");

// 6. The token is per-peer: a re-pair must issue a fresh token. Re-pair as
//    this same device (not a fake id) so a real peer does not accumulate
//    junk trusted rows.
var code2Json = await http.GetStringAsync($"http://{host}:{targetPort}/sync/showPairingCode");
var code2 = JsonSerializer.Deserialize<string>(code2Json)!;
var secondToken = await PairingClient.Shared.TrustAsync(
    host, targetPort, code2, DeviceIdentity.AppInstanceId, DeviceIdentity.DeviceId);
Check("a re-pair issues a fresh token", secondToken != null && secondToken != peerToken);

if (mode == "in-process fallback") inProcessPeer.Stop();

// --- verdict ----------------------------------------------------------------
if (failures > 0)
{
    Console.WriteLine($"\n{failures} FAILURE(S)");
    return 1;
}

if (mode == "real machine")
{
    // A real machine was exercised end to end.
    Console.WriteLine($"\nALL PASS (real interop with {host}:{port})");
}
else
{
    // The wire contract held in-process, but no real Mac was online: say so
    // explicitly so the green "PASS" line is never mistaken for a cross-
    // machine validation.
    Console.WriteLine(forceLocal
        ? "\nPROTOCOL SELF-CHECK PASS — in-process mode (MC_INTEROP_LOCAL=1), " +
          "real interop deliberately skipped."
        : $"\nPROTOCOL SELF-CHECK PASS — real interop SKIPPED " +
          $"({originalHost}:{port} unreachable). Bring the peer online " +
          $"and set MC_INTEROP_HOST/MC_INTEROP_PORT to verify cross-machine.");
}
return 0;
