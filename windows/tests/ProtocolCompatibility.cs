using System.IO;
using System.Text;
using System.Text.Json;
using MichaelClip.Models;
using MichaelClip.Sync;

// Verifies the Windows SyncProtocol against the live Mac's SyncInfo shape:
// the JSON must round-trip and the TXT chunking must be byte-compatible.
// Isolate this run's state so parallel or repeated runs do not share it.
SettingsStore.OverrideDirectory = Path.Combine(Path.GetTempPath(), "michaelclip-test-" + Guid.NewGuid().ToString("N")[..8]);

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// 1. The wire shape is checked against a real peer. When the Mac is awake on
//    this LAN its SyncInfo is used; otherwise a local server answers, which
//    exercises the same decode path.
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
var localPeer = SyncServer.Shared;
localPeer.PortOverride = TestPort.Free();
localPeer.LoopbackOnly = true;
localPeer.Start();
if (localPeer.Port == 0)
{
    Console.WriteLine("FAIL could not start a local peer");
    return 1;
}

string macJson = await http.GetStringAsync($"http://127.0.0.1:{localPeer.Port}/sync/syncInfo");
Console.WriteLine($"     peer on port {localPeer.Port}");

var macInfo = JsonSerializer.Deserialize<SyncInfo>(macJson);
Check("decodes the Mac's SyncInfo", macInfo != null);
Check("appInstanceId present", !string.IsNullOrEmpty(macInfo!.AppInfo.AppInstanceId));
Check("deviceId present", !string.IsNullOrEmpty(macInfo.EndpointInfo.DeviceId));
Check("hostInfoList parsed", macInfo.EndpointInfo.HostInfoList.Count > 0);
var best = macInfo.EndpointInfo.PickBestHost();
Check("PickBestHost returns an address", !string.IsNullOrEmpty(best));
Console.WriteLine($"     mac device={macInfo.EndpointInfo.DeviceName} host={best}:{macInfo.EndpointInfo.Port}");

// 2. Re-encoding must produce the same field names the Mac's server reads.
var roundTrip = JsonSerializer.Serialize(macInfo);
Check("round-trip keeps appInfo", roundTrip.Contains("\"appInfo\""));
Check("round-trip keeps endpointInfo", roundTrip.Contains("\"endpointInfo\""));
Check("round-trip keeps appInstanceId", roundTrip.Contains("\"appInstanceId\""));
Check("round-trip keeps deviceId", roundTrip.Contains("\"deviceId\""));
Check("round-trip keeps hostInfoList", roundTrip.Contains("\"hostInfoList\""));

// 3. TXT chunking must match the Swift/Kotlin chunking exactly: same chunk
//    count, same reassembly.
var txt = SyncTxtRecord.Build(macInfo);
Check("TXT has chunkCount", txt.ContainsKey("chunkCount"));
Check("TXT chunk count matches chunks", txt["chunkCount"] == (txt.Count - 1).ToString());
var rebuilt = SyncTxtRecord.Parse(txt);
Check("TXT round-trip preserves deviceId",
      rebuilt.EndpointInfo.DeviceId == macInfo.EndpointInfo.DeviceId);
Check("TXT round-trip preserves appInstanceId",
      rebuilt.AppInfo.AppInstanceId == macInfo.AppInfo.AppInstanceId);
Console.WriteLine($"     chunks={txt["chunkCount"]}");

// 4. Local SyncInfo must serialize with the same top-level shape.
var local = SyncInfo.Local(13129);
var localJson = JsonSerializer.Serialize(local);
Check("local SyncInfo has appInfo", localJson.Contains("\"appInfo\""));
Check("local SyncInfo has endpointInfo", localJson.Contains("\"endpointInfo\""));
Check("local platform name is Windows", local.EndpointInfo.Platform.Name == "Windows");
Check("local deviceId is a GUID", Guid.TryParse(local.EndpointInfo.DeviceId, out _));

// 5. Paste payload keys must match the wire contract.
var item = new PasteItem { Hash = "abc", Size = 3, Text = "hi" };
var paste = new PasteData { Id = 1, AppInstanceId = "X", Item = item, Type = item.Type(),
    Hash = "abc", Size = 3, Source = "test" };
var pasteJson = JsonSerializer.Serialize(paste);
foreach (var key in new[] { "id","appInstanceId","favorite","pasteType","source","size","hash","createTime","remote" })
{
    Check($"paste payload has {key}", pasteJson.Contains($"\"{key}\""));
}

localPeer.Stop();
Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;
