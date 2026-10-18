import Foundation
import Network

// MARK: - mDNS discovery, mirrors DesktopPasteBonjourService
// Advertises and browses _crosspasteService._tcp.local. The same service type
// the Kotlin app registers, so real CrossPaste instances show up here and this
// instance shows up there.

@MainActor
final class BonjourService: NSObject, ObservableObject {
    static let shared = BonjourService()

    @Published var discovered: [DiscoveredDevice] = []
    @Published var isAdvertising = false
    @Published var advertiseError: String?

    private var browser: NWBrowser?
    private var listener: NWListener?
    private var serverPort: Int = 0

    /// Peers found over UDP because the system mDNS path yielded nothing.
    /// Merged into `discovered` so the UI has one list to render.
    private var broadcastPeers: [BroadcastDiscovery.BroadcastPeer] = []
    private var broadcastObserver: NSObjectProtocol?

    struct DiscoveredDevice: Identifiable, Equatable {
        var id: String { endpoint.endpointInfo.deviceId }
        let endpoint: SyncInfo
        let resolvedHost: String?
        let resolvedPort: Int

        static func == (lhs: DiscoveredDevice, rhs: DiscoveredDevice) -> Bool {
            lhs.id == rhs.id && lhs.resolvedHost == rhs.resolvedHost
        }
    }

    // MARK: Advertise, mirrors DesktopPasteBonjourService.start()

    func startAdvertising(port: Int) {
        stopAdvertising()
        serverPort = port

        do {
            let txtRecord = try SyncTXTRecord.build(from: SyncInfo.local(port: port))
            let data = NetService.data(fromTXTRecord: txtRecord.mapValues { Data($0.utf8) })

            let service = NetService(domain: "local.", type: "_crosspasteService._tcp.", name: DeviceIdentity.deviceName, port: Int32(port))
            service.setTXTRecord(data)
            service.delegate = self
            service.publish()

            advertiser = service
            advertiseError = nil
        } catch {
            isAdvertising = false
            advertiseError = error.localizedDescription
        }
    }

    func stopAdvertising() {
        advertiser?.stop()
        advertiser = nil
        isAdvertising = false
    }

    private var advertiser: NetService?

    // MARK: Browse, mirrors DesktopServiceListener

    func startBrowsing() {
        stopBrowsing()
        let browser = NWBrowser(for: .bonjour(type: "_crosspasteService._tcp", domain: nil), using: .tcp)
        browser.browseResultsChangedHandler = { [weak self] results, _ in
            Task { @MainActor in
                self?.handleBrowseResults(results)
            }
        }
        browser.start(queue: .main)
        self.browser = browser

        // Fold in UDP peers as they arrive, so a device whose mDNS daemon is
        // dead still shows up in the same list.
        broadcastObserver = NotificationCenter.default.addObserver(
            forName: .broadcastPeersChanged, object: nil, queue: .main
        ) { [weak self] _ in
            Task { @MainActor in
                self?.mergeBroadcastPeers()
            }
        }
        mergeBroadcastPeers()
    }

    func stopBrowsing() {
        browser?.cancel()
        browser = nil
        if let observer = broadcastObserver {
            NotificationCenter.default.removeObserver(observer)
            broadcastObserver = nil
        }
        broadcastPeers.removeAll()
        discovered.removeAll()
    }

    private func mergeBroadcastPeers() {
        broadcastPeers = BroadcastDiscovery.shared.peers
        for peer in broadcastPeers {
            // mDNS already reported this device; keep the richer record.
            if discovered.contains(where: { $0.endpoint.endpointInfo.deviceName == peer.name }) {
                continue
            }
            let info = SyncInfo.placeholder(deviceName: peer.name, host: peer.host, port: Int(peer.port))
            let device = DiscoveredDevice(endpoint: info, resolvedHost: peer.host, resolvedPort: Int(peer.port))
            if !discovered.contains(where: { $0.id == device.id }) {
                discovered.append(device)
            }
        }
    }

    private var resolvers: [String: NetService] = [:]

    private func handleBrowseResults(_ results: Set<NWBrowser.Result>) {
        NSLog("MichaelClip: browse results = \(results.count)")
        var seen = Set<String>()

        for result in results {
            guard case .service(let name, let type, let domain, _) = result.endpoint else { continue }

            // Skip our own advertisement: compare against the name we published.
            if name == DeviceIdentity.deviceName { continue }

            seen.insert(name)

            if resolvers[name] == nil {
                let resolver = NetService(domain: domain, type: type, name: name)
                resolver.delegate = self
                resolvers[name] = resolver
            }
            resolvers[name]?.resolve(withTimeout: 5)
        }

        // Drop devices that disappeared from the browse results.
        for (name, resolver) in resolvers where !seen.contains(name) {
            resolver.stop()
            resolvers.removeValue(forKey: name)
            discovered.removeAll { $0.name == name }
        }
    }
}

// MARK: - DiscoveredDevice name key used for bookkeeping

private extension BonjourService.DiscoveredDevice {
    var name: String { endpoint.endpointInfo.deviceName }
}

extension BonjourService: NetServiceDelegate {
    nonisolated func netServiceDidPublish(_ sender: NetService) {
        Task { @MainActor in
            self.isAdvertising = true
        }
    }

    nonisolated func netService(_ sender: NetService, didNotPublish errorDict: [String: NSNumber]) {
        Task { @MainActor in
            self.isAdvertising = false
            self.advertiseError = "publish failed: " + errorDict.description
        }
    }

    nonisolated func netServiceDidResolveAddress(_ sender: NetService) {
        guard let txtData = sender.txtRecordData() else { return }
        let record = NetService.dictionary(fromTXTRecord: txtData).mapValues { String(decoding: $0, as: UTF8.self) }

        Task { @MainActor in
            guard let info = try? SyncTXTRecord.parse(record) else { return }
            let host = sender.hostName ?? info.endpointInfo.hostInfoList.first?.hostAddress
            let device = BonjourService.DiscoveredDevice(
                endpoint: info,
                resolvedHost: host,
                resolvedPort: sender.port
            )
            if let idx = self.discovered.firstIndex(where: { $0.id == device.id }) {
                self.discovered[idx] = device
            } else {
                self.discovered.append(device)
            }
        }
    }

    nonisolated func netService(_ sender: NetService, didNotResolve errorDict: [String: NSNumber]) {}
}

