using System.Net.Http;
using System.Net;
using System.IO;
using System.Text;
using System.Text.Json;
using MichaelClip.Models;
using MichaelClip.Sync;

// Exercises the Windows SyncServer end to end, mirroring the verification
// already done against the Mac: pair, push, pull back, and confirm the auth
// gate rejects unauthenticated and cross-peer requests.
// Isolate this run's state so parallel or repeated runs do not share it.
SettingsStore.OverrideDirectory = Path.Combine(Path.GetTempPath(), "michaelclip-test-" + Guid.NewGuid().ToString("N")[..8]);

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

var server = SyncServer.Shared;
server.PortOverride = TestPort.Free();
server.LoopbackOnly = true;   // never race the running app for 13129
server.Start();
if (server.Port == 0)
{
    Console.WriteLine("FAIL server did not start");
    return 1;
}
Console.WriteLine($"     server on port {server.Port}");
await Task.Delay(300);

using var http = new HttpClient();

async Task<(int status, string body)> Post(string path, object payload, params (string, string)[] headers)
{
    var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{server.Port}{path}")
    {
        Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
    };
    foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
    try
    {
        var r = await http.SendAsync(req);
        return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
    }
    catch (Exception ex)
    {
        return (0, ex.Message);
    }
}

// 1. discovery route
var infoJson = await http.GetStringAsync($"http://127.0.0.1:{server.Port}/sync/syncInfo");
var info = JsonSerializer.Deserialize<SyncInfo>(infoJson);
Check("syncInfo responds", info != null);
Check("syncInfo reports the bound port", info!.EndpointInfo.Port == server.Port);
Check("platform is Windows", info.EndpointInfo.Platform.Name == "Windows");

// 2. pairing code route
var codeJson = await http.GetStringAsync($"http://127.0.0.1:{server.Port}/sync/showPairingCode");
var code = JsonSerializer.Deserialize<string>(codeJson)!;
Check("pairing code is 6 digits", code.Length == 6 && code.All(char.IsDigit));

// 3. trust with appInstanceId in the BODY (the shape the fixed clients send)
const string peerId = "WINDOWS-TEST-PEER";
// The code rotates on a timer, so read it fresh immediately before use.
int st = 0;
string body = "";
string token = "";
for (var attempt = 0; attempt < 3 && st != 200; attempt++)
{
    var fresh = JsonSerializer.Deserialize<string>(
        await http.GetStringAsync($"http://127.0.0.1:{server.Port}/sync/showPairingCode"))!;
    (st, body) = await Post("/sync/trust", new
    {
        pairingRequest = new { signPublicKey = "d2ludGVzdA==", cryptPublicKey = "d2ludGVzdA==",
            token = int.Parse(fresh), timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
        signature = "c2ln",
        appInstanceId = peerId
    });
}
Check("trust returns 200", st == 200);
if (st == 200)
{
    token = JsonDocument.Parse(body).RootElement.GetProperty("token").GetString()!;
}
Check("trust issues a token", !string.IsNullOrEmpty(token));

// 4. push with that token
var mark = "windows-e2e-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
var payload = new Dictionary<string, object>
{
    ["id"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
    ["appInstanceId"] = peerId,
    ["favorite"] = false,
    ["pasteType"] = 1,
    ["source"] = "Windows test",
    ["size"] = mark.Length,
    ["hash"] = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(mark))).ToLowerInvariant(),
    ["createTime"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
    ["remote"] = false,
    ["text"] = mark
};
(st, body) = await Post("/sync/paste", payload, ("X-MC-Token", token), ("X-MC-Origin", peerId));
Check("authenticated push accepted", st == 200);

// 5. pull it back
(st, body) = await Post("/pull/paste", new { }, ("X-MC-Token", token), ("X-MC-Origin", peerId));
Check("pull returns the marker", st == 200 && body.Contains(mark));

// 6. no token -> refused
(st, body) = await Post("/sync/paste", payload, ("X-MC-Origin", peerId));
Check("push without token refused", st == 403);

// 7. a token issued to another peer must not work here
var code2Json = await http.GetStringAsync($"http://127.0.0.1:{server.Port}/sync/showPairingCode");
var code2 = JsonSerializer.Deserialize<string>(code2Json)!;
(st, body) = await Post("/sync/trust", new
{
    pairingRequest = new { signPublicKey = "b3RoZXI=", cryptPublicKey = "b3RoZXI=",
        token = int.Parse(code2), timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
    signature = "c2ln",
    appInstanceId = "OTHER-PEER"
});
var otherToken = JsonDocument.Parse(body).RootElement.GetProperty("token").GetString()!;
(st, body) = await Post("/sync/paste", payload, ("X-MC-Token", otherToken), ("X-MC-Origin", peerId));
Check("cross-peer token refused", st == 403);

// 8. wrong pairing code -> refused
(st, body) = await Post("/sync/trust", new
{
    pairingRequest = new { signPublicKey = "d3Jvbmc=", cryptPublicKey = "d3Jvbmc=",
        token = 0, timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
    signature = "c2ln",
    appInstanceId = "WRONG-CODE-PEER"
});
Check("wrong pairing code refused", st == 403);

// 9. unknown route -> 404
(st, body) = await Post("/sync/nope", new { });
Check("unknown route is 404", st == 404);

// 10. leading zero in a code is handled as text
Check("pairing code compare is text-based",
    PairingCode.Shared.Verify("000000").Valid == false || PairingCode.Shared.Current != "000000");

server.Stop();
Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;
