import Foundation
import Network

private let mcCRLF = "\r\n"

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

    struct DiscoveredDevice: Identifiable, Equatable, Hashable {
        var id: String { endpoint.endpointInfo.deviceId }
        let endpoint: SyncInfo
        let resolvedHost: String?
        let resolvedPort: Int

        static func == (lhs: DiscoveredDevice, rhs: DiscoveredDevice) -> Bool {
            lhs.id == rhs.id && lhs.resolvedHost == rhs.resolvedHost
        }

        // SyncInfo is not Hashable, so hash on the identity we already compare.
        func hash(into hasher: inout Hasher) {
            hasher.combine(id)
            hasher.combine(resolvedHost)
        }
    }

    // MARK: Advertise, mirrors DesktopPasteBonjourService.start()

    func startAdvertising(port: Int) {
#if os(watchOS)
        // watchOS has no NetService, so a watch cannot advertise itself.
        advertiseError = nil
        isAdvertising = false
#else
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
#endif
    }

    func stopAdvertising() {
#if os(watchOS)
        isAdvertising = false
#else
        advertiser?.stop()
        advertiser = nil
        isAdvertising = false
#endif
    }

#if !os(watchOS)
    private var advertiser: NetService?
#endif

    // MARK: Browse, mirrors DesktopServiceListener

    func startBrowsing() {
        stopBrowsing()
        let browser = NWBrowser(for: .bonjour(type: "_crosspasteService._tcp", domain: nil), using: .tcp)
        browser.browseResultsChangedHandler = { [weak self] results, _ in
            Task { @MainActor in
                self?.handleBrowseResults(results)
            }
        }
        // Browser state tells us whether mDNS is running at all, which is the
        // difference between "no peers" and "discovery never started".
        browser.stateUpdateHandler = { state in
            NSLog("MichaelClip: browser state \(state)")
        }
        // Peer connection attempts are the other place discovery can fail.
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

#if !os(watchOS)
    private var resolvers: [String: NetService] = [:]
#endif

    private func handleBrowseResults(_ results: Set<NWBrowser.Result>) {
        NSLog("MichaelClip: browse results = \(results.count)")
        var seen = Set<String>()

        for result in results {
            guard case .service(let name, let type, let domain, _) = result.endpoint else { continue }

            // Skip our own advertisement: compare against the name we published.
            if name == DeviceIdentity.deviceName { continue }

            seen.insert(name)

#if !os(watchOS)
            if resolvers[name] == nil {
                let resolver = NetService(domain: domain, type: type, name: name)
                resolver.delegate = self
                resolvers[name] = resolver
            }
            resolvers[name]?.resolve(withTimeout: 5)
#endif
            // The TXT route needs NetService to resolve, which does not
            // always call back on iOS. Fetch the info over the connection
            // NWBrowser already resolved for us, so the device still shows up.
            fetchViaConnection(result)
        }

        // Drop devices that disappeared from the browse results.
#if !os(watchOS)
        for (name, resolver) in resolvers where !seen.contains(name) {
            resolver.stop()
            resolvers.removeValue(forKey: name)
            discovered.removeAll { $0.name == name }
        }
#endif
    }
}

// MARK: - DiscoveredDevice name key used for bookkeeping

private extension BonjourService.DiscoveredDevice {
    var name: String { endpoint.endpointInfo.deviceName }
}

#if !os(watchOS)
extension BonjourService: NetServiceDelegate {
    nonisolated func netServiceDidPublish(_ sender: NetService) {
        DiagLog.write("MDNS", "published \(sender.name) port=\(sender.port)")
        Task { @MainActor in
            self.isAdvertising = true
        }
    }

    nonisolated func netService(_ sender: NetService, didNotPublish errorDict: [String: NSNumber]) {
        DiagLog.write("MDNS", "publish failed \(sender.name) \(errorDict.description)")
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
            let host = info.endpointInfo.pickBestHost() ?? sender.hostName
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
#endif

/// Asks the peer directly for its SyncInfo over the connection the
/// browser already resolved. Used as a fallback when the TXT record
/// route does not complete, which happens on iOS.
private extension BonjourService {
    nonisolated func fetchViaConnection(_ result: NWBrowser.Result) {
        let conn = NWConnection(to: result.endpoint, using: .tcp)
        conn.stateUpdateHandler = { [weak self] state in
            if case .ready = state {
                self?.requestSyncInfo(conn, name: Self.name(of: result))
            } else if case .failed = state {
            }
        }
        conn.start(queue: .main)
    }

    private nonisolated static func name(of result: NWBrowser.Result) -> String {
        if case .service(let name, _, _, _) = result.endpoint { return name }
        return ""
    }

    private nonisolated func requestSyncInfo(_ conn: NWConnection, name: String) {
        guard !name.isEmpty else { conn.cancel(); return }
        let body = "GET /sync/syncInfo HTTP/1.1" + mcCRLF
            + "Host: " + name + mcCRLF
            + "Connection: close" + mcCRLF + mcCRLF
        conn.send(content: Data(body.utf8), completion: .contentProcessed { _ in
            conn.receiveMessage { [weak self] data, _, _, _ in
                defer { conn.cancel() }
                guard let self, let data else { return }
                // The reply is a whole HTTP response; strip the header block
                // before handing the body to the decoder.
                let raw = String(decoding: data, as: UTF8.self)
                guard let separator = raw.range(of: mcCRLF + mcCRLF) else {
                    return
                }
                let bodyText = String(raw[separator.upperBound...])
                guard let bodyData = bodyText.data(using: .utf8),
                      let info = try? JSONDecoder().decode(SyncInfo.self, from: bodyData)
                else {
                    return
                }
                Task { @MainActor in
                    // Take the address the peer reported about itself; the
                    // connection's remote endpoint is an ephemeral port.
                    let host = info.endpointInfo.pickBestHost() ?? name
                    // A peer that moved (laptop reconnecting to another
                    // network) keeps its device id, so refresh the remembered
                    // row instead of leaving pushes pointed at a dead IP.
                    KnownPeers.updateAddress(deviceId: info.endpointInfo.deviceId,
                                             host: host, port: Int(info.endpointInfo.port),
                                             appInstanceId: info.appInfo.appInstanceId)
                    let device = DiscoveredDevice(endpoint: info, resolvedHost: host, resolvedPort: Int(info.endpointInfo.port))
                    if let idx = self.discovered.firstIndex(where: { $0.id == device.id }) {
                        self.discovered[idx] = device
                    } else {
                        self.discovered.append(device)
                    }
                }
            }
        })
    }
}
