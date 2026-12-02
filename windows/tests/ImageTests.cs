using System.Net.Http;
using System.Net;
using System.IO;
using System.Text;
using System.Text.Json;
using MichaelClip.Models;
using MichaelClip.Sync;

// Verifies the image sync chain added to the Windows client:
//  1. /pull/file resolves a basePath="images" reference correctly,
//  2. the traversal guard still rejects escaping paths,
//  3. a pushed image item is parsed as file-backed and its bytes are fetched
//     from the sender and delivered to the relay callback.
// Isolate this run's state so parallel or repeated runs do not share it.
SettingsStore.OverrideDirectory = Path.Combine(Path.GetTempPath(), "michaelclip-imgtest-" + Guid.NewGuid().ToString("N")[..8]);

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// A real 1x1 transparent PNG.
var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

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

// 1. /pull/file resolves a bare relative path under the images/ base.
var rel = "sender/day/1/ABCDEF.png";
var imgDir = Path.Combine(SettingsStore.ResolveDirectory(), "images", "sender", "day", "1");
Directory.CreateDirectory(imgDir);
File.WriteAllBytes(Path.Combine(imgDir, "ABCDEF.png"), png);
var (st, body) = await Post("/pull/file", new { relativePath = rel, basePath = "images" });
var ok1 = st == 200;
var b64 = "";
if (ok1)
{
    using var doc = JsonDocument.Parse(body);
    b64 = doc.RootElement.GetProperty("base64").GetString() ?? "";
    ok1 = Convert.FromBase64String(b64).SequenceEqual(png);
}
Check("pull/file resolves images basePath", ok1);

// 2. The legacy form (relativePath already carries the base) must still work.
(st, body) = await Post("/pull/file", new { relativePath = "images/" + rel, basePath = "images" });
var ok2 = st == 200;
if (ok2)
{
    using var doc = JsonDocument.Parse(body);
    var b = doc.RootElement.GetProperty("base64").GetString() ?? "";
    ok2 = Convert.FromBase64String(b).SequenceEqual(png);
}
Check("pull/file accepts base-prefixed relativePath", ok2);

// 3. Traversal guard: a path escaping the data root is refused.
(st, body) = await Post("/pull/file", new { relativePath = "../../secret.txt", basePath = "" });
Check("pull/file rejects path traversal", st != 200);

// 4. A missing file is 404, not a crash.
(st, body) = await Post("/pull/file", new { relativePath = "nope.png", basePath = "images" });
Check("pull/file returns 404 for missing file", st == 404);

// 5. Pair and register the peer so the pushed image can be fetched back.
const string peerId = "IMG-TEST-PEER";
var codeJson = await http.GetStringAsync($"http://127.0.0.1:{server.Port}/sync/showPairingCode");
var freshCode = JsonSerializer.Deserialize<string>(codeJson)!;
(st, body) = await Post("/sync/trust", new
{
    pairingRequest = new { signPublicKey = "aW1n", cryptPublicKey = "aW1n",
        token = int.Parse(freshCode), timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
    signature = "c2ln",
    appInstanceId = peerId
});
var token = JsonDocument.Parse(body).RootElement.GetProperty("token").GetString()!;
KnownPeers.Record(new KnownPeer
{
    DeviceId = peerId,
    DeviceName = "img-test",
    Host = "127.0.0.1",
    Port = server.Port,
    AppInstanceId = peerId,
    PeerToken = token
});

// 6. Push an image item; the receiver must fetch the bytes from the sender
//    and hand the item to the relay callback only after the file is local.
PasteItem? relayed = null;
server.OnRemoteItemAccepted = it => relayed = it;

var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
var itemPayload = new Dictionary<string, object>
{
    ["id"] = now,
    ["appInstanceId"] = peerId,
    ["favorite"] = false,
    ["pasteType"] = 5,
    ["source"] = "img-test",
    ["size"] = png.LongLength,
    ["hash"] = PasteItem.HashOf(rel),
    ["createTime"] = now,
    ["remote"] = false,
    ["relativePathList"] = new[] { rel },
    ["basePath"] = "images",
    ["count"] = 1,
    ["identifiers"] = "image/x-java-image"
};
(st, body) = await Post("/sync/paste", itemPayload, ("X-MC-Token", token), ("X-MC-Origin", peerId));
Check("image push accepted", st == 200);

// The fetch runs off the request thread; give it a moment.
for (var i = 0; i < 20 && relayed is null; i++)
{
    await Task.Delay(200);
}

var okRelay = relayed is { IsFileBacked: true }
    && relayed!.BasePath == "images"
    && relayed.RelativePathList is { Count: 1 }
    && relayed.RelativePathList[0] == rel;
Check("image item parsed as file-backed and relayed after fetch", okRelay);

server.Stop();
Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;
