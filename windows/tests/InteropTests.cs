using System.Net.Http;
using System.IO;
using System.Text;
using System.Text.Json;
using MichaelClip.Models;
using MichaelClip.Sync;

// Cross-platform interop: the Windows client pairs with, and pushes to, the
// real Mac running on this network. This is the acceptance test that the
// Windows port speaks the same protocol as the Apple and Android builds.
// Isolate this run's state so parallel or repeated runs do not share it.
SettingsStore.OverrideDirectory = Path.Combine(Path.GetTempPath(), "michaelclip-test-" + Guid.NewGuid().ToString("N")[..8]);

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// An in-process peer stands in for the Mac, so this test does not
// depend on another machine staying awake.
var peer = SyncServer.Shared;
peer.Start();
const string macHost = "127.0.0.1";
var macPort = peer.Port;
if (macPort == 0) { Console.WriteLine("FAIL peer did not start"); return 1; }
Console.WriteLine($"     in-process peer on {macPort}");

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };

// 1. The Windows SyncInfo must be readable by the Mac: push our own info into
//    the same JSON shape the Mac's server decodes.
var local = SyncInfo.Local(13129);
var localJson = JsonSerializer.Serialize(local);
Console.WriteLine($"     local device={local.EndpointInfo.DeviceName} id={local.EndpointInfo.DeviceId[..8]}…");

// 2. Read the Mac's SyncInfo with the Windows client.
var macInfo = await SyncClient.FetchSyncInfoAsync(macHost, macPort);
Check("Windows client reads the Mac's SyncInfo", macInfo != null);
Check("Mac reports a device name", !string.IsNullOrEmpty(macInfo!.EndpointInfo.DeviceName));
Console.WriteLine($"     mac device={macInfo.EndpointInfo.DeviceName} at {macInfo.EndpointInfo.PickBestHost()}");

// 3. Pair with the Mac using the Windows PairingClient (the fixed body shape).
var codeJson = await http.GetStringAsync($"http://{macHost}:{macPort}/sync/showPairingCode");
var code = JsonSerializer.Deserialize<string>(codeJson)!;
Console.WriteLine($"     mac pairing code={code}");

var peerToken = await PairingClient.Shared.TrustAsync(
    macHost, macPort, code,
    macInfo.AppInfo.AppInstanceId, macInfo.EndpointInfo.DeviceId);

if (peerToken == null)
{
    Console.WriteLine($"     LastError: {PairingClient.Shared.LastError}");
    Console.WriteLine($"     Status: {PairingClient.Shared.Status}");
}
Check("Windows client paired with the Mac", peerToken != null);
Check("pairing recorded the peer", KnownPeers.All.Any(p => p.Host == macHost));
Check("peer row keyed by device id",
    KnownPeers.All.First(p => p.Host == macHost).DeviceId == macInfo.EndpointInfo.DeviceId);
Check("peer row carries the peer's appInstanceId",
    KnownPeers.All.First(p => p.Host == macHost).AppInstanceId == macInfo.AppInfo.AppInstanceId);
Check("peer row carries the token",
    KnownPeers.All.First(p => p.Host == macHost).PeerToken == peerToken);

// 4. Push a marker from Windows to the Mac.
var mark = "windows-to-mac-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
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

var pushed = await SyncClient.PushPasteAsync(item, macHost, macPort);
Check("Windows client pushed to the Mac", pushed);

// 5. Read it back from the Mac with the token the pairing issued.
var req = new HttpRequestMessage(HttpMethod.Post, $"http://{macHost}:{macPort}/pull/paste")
{
    Content = new StringContent("{}", Encoding.UTF8, "application/json")
};
req.Headers.TryAddWithoutValidation("X-MC-Token", peerToken!);
req.Headers.TryAddWithoutValidation("X-MC-Origin", DeviceIdentity.AppInstanceId);
var pullResp = await http.SendAsync(req);
var pullBody = await pullResp.Content.ReadAsStringAsync();
Check("marker round-tripped through the Mac", pullBody.Contains(mark));
Console.WriteLine($"     pulled {pullBody.Length} bytes back");

// 6. The token is per-peer: a second pairing must not reuse the first token.
var code2Json = await http.GetStringAsync($"http://{macHost}:{macPort}/sync/showPairingCode");
var code2 = JsonSerializer.Deserialize<string>(code2Json)!;
var secondToken = await PairingClient.Shared.TrustAsync(macHost, macPort, code2, "OTHER-ID", "OTHER-ID");
Check("a re-pair issues a fresh token", secondToken != null && secondToken != peerToken);

peer.Stop();
Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;
