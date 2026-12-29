import Foundation

// MARK: - Sync protocol, mirrors com.crosspaste.dto.sync.*
// Wire format matches the Kotlin data classes so this client can talk to the
// real CrossPaste desktop app: mDNS advertises _crosspasteService._tcp.local.
// with the SyncInfo JSON Base64-encoded and chunked across TXT records.

struct SyncAppInfo: Codable {
    let appInstanceId: String
    let appVersion: String
    let appRevision: String
    let userName: String
    let pairingVersion: Int
}

struct SyncHostInfo: Codable {
    let networkPrefixLength: Int
    let hostAddress: String
    let lastSeen: Int64
}

struct SyncPlatform: Codable {
    let name: String
    let arch: String
    let bitMode: Int
    let version: String
}

struct SyncEndpointInfo: Codable {
    let deviceId: String
    let deviceName: String
    let platform: SyncPlatform
    let hostInfoList: [SyncHostInfo]
    let port: Int

    /// Selects the best reachable host address on the local network.
    /// Prefers matching the local subnet (e.g. 192.168.1.x), then common LAN prefixes,
    /// avoiding cellular or virtual carrier interfaces.
    func pickBestHost() -> String? {
        let ips = hostInfoList.map(\.hostAddress)
        guard !ips.isEmpty else { return nil }

        let localIPs = NetworkInfo.localHostInfoList().map(\.hostAddress)
        for localIP in localIPs {
            let parts = localIP.split(separator: ".")
            if parts.count == 4 {
                let subnet = parts.prefix(3).joined(separator: ".") + "."
                if let match = ips.first(where: { $0.hasPrefix(subnet) }) {
                    return match
                }
            }
        }

        if let match = ips.first(where: { $0.hasPrefix("192.168.") }) {
            return match
        }

        if let match = ips.first(where: {
            guard $0.hasPrefix("172.") else { return false }
            let parts = $0.split(separator: ".")
            if parts.count > 1, let second = Int(parts[1]), second >= 16 && second <= 31 {
                return true
            }
            return false
        }) {
            return match
        }

        if let match = ips.first(where: { $0.hasPrefix("10.") }) {
            return match
        }

        return ips.first
    }
}

struct SyncInfo: Codable {
    let appInfo: SyncAppInfo
    let endpointInfo: SyncEndpointInfo

    /// Minimal SyncInfo for a peer found over the UDP fallback, which carries
    /// only a name and an address. Enough for the UI to list the device and
    /// for pairing to target it.
    static func placeholder(deviceName: String, host: String, port: Int) -> SyncInfo {
        SyncInfo(
            appInfo: SyncAppInfo(
                appInstanceId: deviceName,
                appVersion: "",
                appRevision: "",
                userName: "",
                pairingVersion: 3
            ),
            endpointInfo: SyncEndpointInfo(
                deviceId: deviceName,
                deviceName: deviceName,
                platform: SyncPlatform(name: "Unknown", arch: "", bitMode: 0, version: ""),
                hostInfoList: [
                    SyncHostInfo(networkPrefixLength: 24, hostAddress: host, lastSeen: 0)
                ],
                port: port
            )
        )
    }

    static func local(port: Int) -> SyncInfo {
        SyncInfo(
            appInfo: SyncAppInfo(
                appInstanceId: DeviceIdentity.appInstanceId,
                appVersion: Brand.version,
                appRevision: Brand.revision,
                userName: NSUserName(),
                pairingVersion: 3
            ),
            endpointInfo: SyncEndpointInfo(
                deviceId: DeviceIdentity.deviceId,
                deviceName: DeviceIdentity.deviceName,
                platform: SyncPlatform(
                    name: PlatformInfo.current.name,
                    arch: PlatformInfo.current.arch,
                    bitMode: PlatformInfo.current.bitMode,
                    version: PlatformInfo.current.version
                ),
                hostInfoList: NetworkInfo.localHostInfoList(),
                port: port
            )
        )
    }
}

// MARK: - mDNS advertisement, mirrors DesktopPasteBonjourService

enum SyncTXTRecord {
    static let chunkCountKey = "chunkCount"

    static func build(from info: SyncInfo) throws -> [String: String] {
        let data = try JSONEncoder().encode(info)
        let b64 = data.base64EncodedString()
        var chunks: [String] = []
        var start = b64.startIndex
        while start < b64.endIndex {
            let end = b64.index(start, offsetBy: 200, limitedBy: b64.endIndex) ?? b64.endIndex
            chunks.append(String(b64[start..<end]))
            start = end
        }
        var record = [chunkCountKey: String(chunks.count)]
        for (i, chunk) in chunks.enumerated() {
            record["chunk" + String(i)] = chunk
        }
        return record
    }

    static func parse(_ record: [String: String]) throws -> SyncInfo {
        guard let countStr = record[chunkCountKey],
              let count = Int(countStr) else {
            throw SyncError.malformedTXT
        }
        var b64 = ""
        for i in 0..<count {
            guard let chunk = record["chunk" + String(i)] else {
                throw SyncError.malformedTXT
            }
            b64 += chunk
        }
        guard let data = Data(base64Encoded: b64) else {
            throw SyncError.malformedTXT
        }
        return try JSONDecoder().decode(SyncInfo.self, from: data)
    }
}

enum SyncError: Error, LocalizedError {
    case malformedTXT
    case notAdvertising
    case connectionFailed(String)
    /// The peer answered 403 even after the token recovery, so it holds no
    /// record of this device: the pairing only exists in one direction.
    /// Distinct from a connection failure because the repair is different —
    /// re-pairing from here, not waiting for the network.
    case notPaired

    var errorDescription: String? {
        switch self {
        case .malformedTXT: return "Malformed mDNS TXT record"
        case .notAdvertising: return "Service is not advertising"
        case .connectionFailed(let reason): return "Connection failed: " + reason
        case .notPaired: return "Not paired on that device"
        }
    }
}

// MARK: - Local network info, mirrors NetworkInterfaceInfo.toHostInfo()

enum NetworkInfo {
    static func localHostInfoList() -> [SyncHostInfo] {
        var list: [SyncHostInfo] = []
        var pointer: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&pointer) == 0, let first = pointer else { return list }
        defer { freeifaddrs(pointer) }

        var cursor: UnsafeMutablePointer<ifaddrs>? = first
        while let current = cursor {
            defer { cursor = current.pointee.ifa_next }
            guard let addr = current.pointee.ifa_addr,
                  current.pointee.ifa_flags & UInt32(IFF_UP) != 0,
                  current.pointee.ifa_flags & UInt32(IFF_LOOPBACK) == 0,
                  addr.pointee.sa_family == UInt8(AF_INET) else { continue }

            // VPN / TUN interfaces (e.g. Clash's 198.18.0.1 on utun11) are not
            // reachable from LAN peers. Advertising them in hostInfoList lets a
            // peer whose PickBestHost matches that subnet dial a dead address.
            let iface = String(cString: current.pointee.ifa_name)
            if iface.hasPrefix("utun") { continue }

            var hostname = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            let result = getnameinfo(
                addr, socklen_t(addr.pointee.sa_len),
                &hostname, socklen_t(hostname.count),
                nil, 0, NI_NUMERICHOST
            )
            guard result == 0 else { continue }
            let host = String(cString: hostname)
            if Self.isVirtualAddress(host) { continue }

            var prefix = 24
            if let mask = current.pointee.ifa_netmask {
                var buf = [CChar](repeating: 0, count: Int(NI_MAXHOST))
                if getnameinfo(mask, socklen_t(mask.pointee.sa_len), &buf, socklen_t(buf.count), nil, 0, NI_NUMERICHOST) == 0,
                   let p = prefixLength(from: buf) {
                    prefix = p
                }
            }

            list.append(SyncHostInfo(
                networkPrefixLength: prefix,
                hostAddress: host,
                lastSeen: Int64(Date().timeIntervalSince1970 * 1000)
            ))
        }
        return list
    }

    /// RFC 2544 benchmarking (198.18.0.0/15, used by Clash/Surge fake-ip TUN),
    /// CGNAT (100.64.0.0/10), link-local (169.254.0.0/16) and loopback are
    /// never valid LAN sync targets.
    private static func isVirtualAddress(_ ip: String) -> Bool {
        if ip.hasPrefix("127.") || ip.hasPrefix("169.254.") { return true }
        if ip.hasPrefix("198.18.") || ip.hasPrefix("198.19.") { return true }
        if ip.hasPrefix("100."), let second = Int(ip.split(separator: ".").dropFirst().first ?? ""),
           (64...127).contains(second) { return true }
        return false
    }

    private static func prefixLength(from netmask: [CChar]) -> Int? {
        let parts = String(cString: netmask).split(separator: ".").compactMap { Int($0) }
        guard parts.count == 4 else { return nil }
        return parts.reduce(0) { $0 + $1.nonzeroBitCount }
    }
}

