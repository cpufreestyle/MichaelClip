using System.Text.Json.Serialization;
using System.Linq;
using MichaelClip.Sync;

namespace MichaelClip.Models;

// MARK: - Sync protocol, mirrors com.crosspaste.dto.sync.*
// Wire format matches the Kotlin data classes and the Swift port, so this
// client interoperates with the real CrossPaste desktop app and with the
// macOS / iOS / Android builds of MichaelClip. mDNS advertises
// _crosspasteService._tcp.local. with the SyncInfo JSON Base64-encoded and
// chunked across TXT records.

public sealed class SyncAppInfo
{
    [JsonPropertyName("appInstanceId")] public string AppInstanceId { get; set; } = "";
    [JsonPropertyName("appVersion")] public string AppVersion { get; set; } = "";
    [JsonPropertyName("appRevision")] public string AppRevision { get; set; } = "";
    [JsonPropertyName("userName")] public string UserName { get; set; } = "";
    [JsonPropertyName("pairingVersion")] public int PairingVersion { get; set; } = 3;
}

public sealed class SyncHostInfo
{
    [JsonPropertyName("networkPrefixLength")] public int NetworkPrefixLength { get; set; }
    [JsonPropertyName("hostAddress")] public string HostAddress { get; set; } = "";
    [JsonPropertyName("lastSeen")] public long LastSeen { get; set; }
}

public sealed class SyncPlatform
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("arch")] public string Arch { get; set; } = "";
    [JsonPropertyName("bitMode")] public int BitMode { get; set; }
    [JsonPropertyName("version")] public string Version { get; set; } = "";
}

public sealed class SyncEndpointInfo
{
    [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = "";
    [JsonPropertyName("deviceName")] public string DeviceName { get; set; } = "";
    [JsonPropertyName("platform")] public SyncPlatform Platform { get; set; } = new();
    [JsonPropertyName("hostInfoList")] public List<SyncHostInfo> HostInfoList { get; set; } = new();
    [JsonPropertyName("port")] public int Port { get; set; }

    /// Selects the best reachable host address on the local network. Prefers
    /// the address that shares a subnet with this machine, then common LAN
    /// prefixes, avoiding cellular and virtual carrier interfaces.
    public string? PickBestHost()
    {
        if (HostInfoList.Count == 0) return null;
        var ips = HostInfoList.Select(h => h.HostAddress).Where(s => !string.IsNullOrEmpty(s)).ToList();
        if (ips.Count == 0) return null;

        foreach (var local in NetworkInfo.LocalHostInfoList().Select(h => h.HostAddress))
        {
            var parts = local.Split('.');
            if (parts.Length == 4)
            {
                var subnet = string.Join('.', parts.Take(3)) + ".";
                var match = ips.FirstOrDefault(ip => ip.StartsWith(subnet, StringComparison.Ordinal));
                if (match != null) return match;
            }
        }

        return ips.FirstOrDefault(ip => ip.StartsWith("192.168.", StringComparison.Ordinal))
            ?? ips.FirstOrDefault(ip => ip.StartsWith("172.", StringComparison.Ordinal) && IsPrivate172(ip))
            ?? ips.FirstOrDefault(ip => ip.StartsWith("10.", StringComparison.Ordinal))
            ?? ips.FirstOrDefault();
    }

    private static bool IsPrivate172(string ip)
    {
        var parts = ip.Split('.');
        return parts.Length > 1 && int.TryParse(parts[1], out var second) && second is >= 16 and <= 31;
    }
}

public sealed class SyncInfo
{
    [JsonPropertyName("appInfo")] public SyncAppInfo AppInfo { get; set; } = new();
    [JsonPropertyName("endpointInfo")] public SyncEndpointInfo EndpointInfo { get; set; } = new();

    /// Minimal SyncInfo for a peer found over the UDP fallback, which carries
    /// only a name and an address. Enough for the UI to list the device and
    /// for pairing to target it.
    public static SyncInfo Placeholder(string deviceName, string host, int port) => new()
    {
        AppInfo = new SyncAppInfo
        {
            AppInstanceId = deviceName, AppVersion = "", AppRevision = "",
            UserName = "", PairingVersion = 3
        },
        EndpointInfo = new SyncEndpointInfo
        {
            DeviceId = deviceName, DeviceName = deviceName,
            Platform = new SyncPlatform { Name = "Unknown", Arch = "", BitMode = 0, Version = "" },
            HostInfoList = new List<SyncHostInfo>
            {
                new() { NetworkPrefixLength = 24, HostAddress = host, LastSeen = 0 }
            },
            Port = port
        }
    };

    public static SyncInfo Local(int port) => new()
    {
        AppInfo = new SyncAppInfo
        {
            AppInstanceId = DeviceIdentity.AppInstanceId,
            AppVersion = Brand.Version,
            AppRevision = Brand.Revision,
            UserName = Environment.UserName,
            PairingVersion = 3
        },
        EndpointInfo = new SyncEndpointInfo
        {
            DeviceId = DeviceIdentity.DeviceId,
            DeviceName = DeviceIdentity.DeviceName,
            Platform = new SyncPlatform
            {
                Name = "Windows",
                Arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
                BitMode = Environment.Is64BitOperatingSystem ? 64 : 32,
                Version = Environment.OSVersion.Version.ToString()
            },
            HostInfoList = NetworkInfo.LocalHostInfoList(),
            Port = port
        }
    };
}

public enum SyncError
{
    MalformedTxt,
    NotAdvertising,
    ConnectionFailed
}
