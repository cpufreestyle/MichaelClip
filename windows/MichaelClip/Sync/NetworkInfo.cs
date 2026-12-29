using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - Local network info, mirrors NetworkInterfaceInfo.toHostInfo()
// Reports every live non-loopback IPv4 address with its prefix length, so a
// peer can pick the address that shares a subnet with it.

public static class NetworkInfo
{
    public static List<SyncHostInfo> LocalHostInfoList()
    {
        var list = new List<SyncHostInfo>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback
                or NetworkInterfaceType.Tunnel) continue;
            if (IsVirtualAdapter(ni.Name)) continue;

            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                if (IPAddress.IsLoopback(ua.Address)) continue;
                if (IsVirtualAddress(ua.Address)) continue;

                list.Add(new SyncHostInfo
                {
                    NetworkPrefixLength = PrefixLength(ua.IPv4Mask),
                    HostAddress = ua.Address.ToString(),
                    LastSeen = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });
            }
        }
        return list;
    }

    /// VPN / TUN adapters (Clash, Wintun, WireGuard, Hyper-V) are not LAN
    /// reachable. Their fake-ip subnet (198.18.0.0/15) would otherwise win
    /// PickBestHost's subnet match when both peers run the same proxy.
    private static bool IsVirtualAdapter(string name)
    {
        foreach (var token in new[] { "tun", "tap", "wintun", "clash", "wireguard", "veth", "wsl" })
        {
            if (name.Contains(token, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool IsVirtualAddress(IPAddress address)
    {
        var b = address.GetAddressBytes();
        if (b[0] == 127 || (b[0] == 169 && b[1] == 254)) return true;
        if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return true;
        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
        return false;
    }

    private static int PrefixLength(IPAddress mask)
    {
        var bytes = mask.GetAddressBytes();
        var bits = 0;
        foreach (var b in bytes)
        {
            var v = b;
            while (v != 0)
            {
                bits += v & 1;
                v >>= 1;
            }
        }
        return bits;
    }

    /// Subnet-directed broadcast address for every live IPv4 interface,
    /// used by the UDP discovery fallback.
    public static List<string> BroadcastTargets()
    {
        var outList = new List<string>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback
                or NetworkInterfaceType.Tunnel) continue;
            if (IsVirtualAdapter(ni.Name)) continue;

            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                if (IsVirtualAddress(ua.Address)) continue;
                var addr = ua.Address.GetAddressBytes();
                var mask = ua.IPv4Mask.GetAddressBytes();
                var bcast = new byte[4];
                for (var i = 0; i < 4; i++)
                {
                    bcast[i] = (byte)(addr[i] | ~mask[i]);
                }
                var text = new IPAddress(bcast).ToString();
                if (!outList.Contains(text)) outList.Add(text);
            }
        }

        if (!outList.Contains("255.255.255.255")) outList.Add("255.255.255.255");
        return outList;
    }
}
