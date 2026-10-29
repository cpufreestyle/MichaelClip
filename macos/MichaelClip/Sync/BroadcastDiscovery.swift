import Foundation
import Network

extension Notification.Name {
    /// Posted when BroadcastDiscovery finds or loses a peer.
    static let broadcastPeersChanged = Notification.Name("MichaelClipBroadcastPeersChanged")
}

/// File scope so nonisolated receive closures can read them without a hop
/// to the main actor.
private let probePortValue: UInt16 = 13129
private let magicValue = "MICHAELCLIP-DISCOVER-V1"

// MARK: - UDP broadcast discovery fallback
// NsdManager on Android depends on the system mDNS daemon, which some OEM
// builds (notably HyperOS) leave dead. Both ends therefore also speak this
// simple UDP protocol: a probe names the sender, and every peer that hears it
// answers directly. Works on any subnet that passes broadcast traffic.

@MainActor
final class BroadcastDiscovery: ObservableObject {
    static let shared = BroadcastDiscovery()

    /// Mirrors the Android side so the two implementations interoperate.
    static let probePort: UInt16 = probePortValue
    static let magic = magicValue

    @Published var peers: [BroadcastPeer] = []

    struct BroadcastPeer: Identifiable, Equatable {
        var id: String { name }
        let name: String
        let host: String
        let port: UInt16
    }

    private var listener: NWListener?
    private var timer: Timer?

    func start() {
        stop()
        NSLog("MichaelClip: broadcast discovery starting")
        startListener()
        startProbing()
    }

    func stop() {
        timer?.invalidate()
        timer = nil
        listener?.cancel()
        listener = nil
        peers.removeAll()
    }

    // MARK: Listen for probes from Android peers

    private func startListener() {
        do {
            let params = NWParameters.udp
            params.allowLocalEndpointReuse = true
            let probePort = Self.probePort
            let l = try NWListener(using: params, on: NWEndpoint.Port(rawValue: probePort)!)
            l.newConnectionHandler = { [weak self] conn in
                conn.start(queue: .main)
                self?.receive(on: conn)
            }
            l.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    NSLog("MichaelClip: broadcast listener ready on \(probePort)")
                case .failed(let err):
                    NSLog("MichaelClip: broadcast listener failed \(err)")
                default:
                    break
                }
            }
            l.start(queue: .main)
            listener = l
        } catch {
            NSLog("MichaelClip: broadcast listener failed: \(error)")
        }
    }

    nonisolated private func receive(on conn: NWConnection) {
        conn.receiveMessage { [weak self] data, _, _, _ in
            defer { self?.receive(on: conn) }
            guard
                let self,
                let data,
                let msg = String(data: data, encoding: .utf8),
                msg.hasPrefix(magicValue)
            else { return }
            let name = String(msg.dropFirst(magicValue.count + 1))
            guard !name.isEmpty else { return }

            // Answer so the Android peer learns about us too.
            let host = Self.host(of: conn.currentPath?.remoteEndpoint)
            Task { @MainActor in
                if let host {
                    self.answer(to: host)
                }
                self.record(name: name, host: host)
            }
        }
    }

    // MARK: Probe for Android peers

    private func startProbing() {
        timer = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.sendProbe() }
        }
        timer?.tolerance = 1
        sendProbe()
    }

    private func sendProbe() {
        guard let payload = (Self.magic + "|" + DeviceIdentity.deviceName).data(using: .utf8) else { return }
        for target in broadcastTargets() {
            send(payload, to: target)
        }
    }

    private func send(_ payload: Data, to host: String) {
        let conn = NWConnection(
            to: NWEndpoint.hostPort(host: NWEndpoint.Host(host), port: NWEndpoint.Port(rawValue: Self.probePort)!),
            using: .udp
        )
        conn.start(queue: .main)
        conn.send(content: payload, completion: .contentProcessed { _ in
            conn.cancel()
        })
    }

    private func answer(to host: String) {
        guard let payload = (Self.magic + "|" + DeviceIdentity.deviceName).data(using: .utf8) else { return }
        send(payload, to: host)
    }

    private func record(name: String, host: String?) {
        guard let host, name != DeviceIdentity.deviceName else { return }
        let peer = BroadcastPeer(name: name, host: host, port: Self.probePort)
        if !peers.contains(peer) {
            peers.append(peer)
            NotificationCenter.default.post(name: .broadcastPeersChanged, object: nil)
        }
        NSLog("MichaelClip: broadcast peer \(name) at \(host)")
    }

    /// NWEndpoint exposes no hostname property; the debug description carries
    /// the literal address for both .hostPort and .service endpoints.
    nonisolated static func host(of endpoint: NWEndpoint?) -> String? {
        guard let endpoint else { return nil }
        let text = endpoint.debugDescription
        guard let range = text.range(of: ":", options: .backwards) else { return text }
        return String(text[text.startIndex..<range.lowerBound])
    }

    /// Subnet-directed broadcast address for every active IPv4 interface,
    /// derived from the interface address and netmask via getifaddrs.
    private func broadcastTargets() -> [String] {
        var out: [String] = []
        var addrs: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&addrs) == 0, let first = addrs else { return ["255.255.255.255"] }
        defer { freeifaddrs(addrs) }

        var cursor: UnsafeMutablePointer<ifaddrs>? = first
        while let cur = cursor {
            defer { cursor = cur.pointee.ifa_next }

            guard
                let ifa_addr = cur.pointee.ifa_addr,
                let ifa_netmask = cur.pointee.ifa_netmask,
                cur.pointee.ifa_flags & UInt32(IFF_UP) != 0,
                cur.pointee.ifa_flags & UInt32(IFF_LOOPBACK) == 0,
                cur.pointee.ifa_flags & UInt32(IFF_BROADCAST) != 0,
                ifa_addr.pointee.sa_family == sa_family_t(AF_INET),
                ifa_netmask.pointee.sa_family == sa_family_t(AF_INET)
            else { continue }

            let addr = withUnsafeBytes(of: ifa_addr.pointee) { ptr -> UInt32 in
                UInt32(bigEndian: ptr.load(fromByteOffset: 4, as: UInt32.self))
            }
            let mask = withUnsafeBytes(of: ifa_netmask.pointee) { ptr -> UInt32 in
                UInt32(bigEndian: ptr.load(fromByteOffset: 4, as: UInt32.self))
            }
            let bcast = addr | ~mask
            let ip = String(
                format: "%u.%u.%u.%u",
                (bcast >> 24) & 0xFF, (bcast >> 16) & 0xFF,
                (bcast >> 8) & 0xFF, bcast & 0xFF
            )
            out.append(ip)
        }

        if !out.contains("255.255.255.255") { out.append("255.255.255.255") }
        return out
    }
}
