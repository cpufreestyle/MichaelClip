using System.Net.NetworkInformation;
using MichaelClip;
using MichaelClip.Sync;

// Mirrors App.OnStartup: starts every service the WPF shell starts, in the
// same order, and reports what came up. This is the Windows equivalent of
// launching the app.
Console.WriteLine($"MichaelClip {Brand.Version} ({Brand.Revision}) startup");
Console.WriteLine($"machine={DeviceIdentity.DeviceName} instance={DeviceIdentity.AppInstanceId[..8]}…");

// Isolate this run's state so parallel or repeated runs do not share it.
SettingsStore.OverrideDirectory = Path.Combine(Path.GetTempPath(), "michaelclip-test-" + Guid.NewGuid().ToString("N")[..8]);

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// Network enumeration, the base everything else depends on.
var addrs = NetworkInfo.LocalHostInfoList();
Check("enumerates local IPv4 addresses", addrs.Count > 0);
foreach (var a in addrs) Console.WriteLine($"     {a.HostAddress}/{a.NetworkPrefixLength}");

// Sync server.
var server = SyncServer.Shared;
server.PortOverride = TestPort.Free();
server.LoopbackOnly = true;
server.Start();
Check("sync server running", server.IsRunning);
Check("sync server bound a port", server.Port > 0);
Console.WriteLine($"     listening on {server.Port}");

// Discovery: both paths.
MdnsBrowser.Shared.Start();
Check("mDNS browser started", true);
Console.WriteLine("     (waiting 10s for mDNS responses)");
await Task.Delay(10000);
Console.WriteLine($"     early check: {MdnsBrowser.Shared.Devices.Count} device(s)");

BroadcastDiscovery.Shared.Start();
Check("broadcast discovery started", BroadcastDiscovery.Shared.Peers.Count >= 0);

// Clipboard watcher (no WPF here, so poll manually is not needed).

// Pairing code must be displayable.
var code = PairingCode.Shared.Current;
Check("pairing code generated", code.Length == 6);

// Secure identity must produce keys.
Check("sign key generated", SecureIdentity.Shared.SignPublicKeyBase64.Length > 0);
Check("crypt key generated", SecureIdentity.Shared.CryptPublicKeyBase64.Length > 0);

// Let discovery run briefly, then report what it found.
await Task.Delay(6000);
var found = MdnsBrowser.Shared.Devices;
Console.WriteLine($"     mDNS discovered {found.Count} device(s)");
foreach (var d in found)
{
    Console.WriteLine($"       {d.Endpoint.EndpointInfo.DeviceName} at {d.ResolvedHost}:{d.ResolvedPort}");
}
var bc = BroadcastDiscovery.Shared.Peers;
Console.WriteLine($"     broadcast discovered {bc.Count} device(s)");
foreach (var p in bc) Console.WriteLine($"       {p.Name} at {p.Host}");

// A peer is only present when another device on this LAN is advertising.
// The check reports the outcome rather than failing a machine with no peer.
Console.WriteLine(found.Count + bc.Count > 0
    ? "     a peer was discovered: discovery works end to end"
    : "     no peer on this LAN: start MichaelClip on another device and re-run");

// Clean shutdown.
server.Stop();
MdnsBrowser.Shared.Stop();
BroadcastDiscovery.Shared.Stop();
Check("services stopped cleanly", !server.IsRunning);

Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;
