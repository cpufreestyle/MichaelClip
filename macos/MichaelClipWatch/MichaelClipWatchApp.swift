import SwiftUI
import WatchKit

// MARK: - watchOS app
// A watch has no pasteboard of its own, so it is a pure client: it browses
// the same _crosspasteService._tcp records the other two platforms
// advertise, pairs with them, and pushes pastes to them.

@main
struct MichaelClipWatchApp: App {
    @StateObject private var theme = ThemeStore.shared
    @StateObject private var store = PasteStore.shared
    @StateObject private var sync = WatchSyncService.shared
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            WatchRootView()
                .environmentObject(theme)
                .environmentObject(store)
                .onAppear {
                    AppPaths.ensureAllExist()
                    sync.start()
                    WatchPasteInbox.shared.startWatchConnectivity()
                }
                .onChange(of: scenePhase) { phase in
                    // Suspension can silently kill the listener; make sure the
                    // sync service is back whenever the app is frontmost again.
                    if phase == .active {
                        sync.start()
                    }
                }
        }
    }
}

// MARK: - Root

struct WatchRootView: View {
    @StateObject private var theme = ThemeStore.shared
    @Environment(\.colorScheme) private var colorScheme
    @State private var selection = 0

    private var scheme: ColorScheme { theme.colorScheme ?? colorScheme }

    var body: some View {
        TabView(selection: $selection) {
            WatchPasteboardView(scheme: scheme)
                .tabItem {
                    Label(L10n.pasteboard, systemImage: "list.bullet.rectangle")
                }
                .tag(0)

            WatchDevicesView(scheme: scheme)
                .tabItem {
                    Label(L10n.devices, systemImage: "display.2")
                }
                .tag(1)

            WatchAboutView(scheme: scheme)
                .tabItem {
                    Label(L10n.about, systemImage: "info.circle")
                }
                .tag(2)
        }
    }
}

// MARK: - Pasteboard

struct WatchPasteboardView: View {
    let scheme: ColorScheme
    @StateObject private var store = PasteStore.shared
    @State private var sentItemId: Int64?

    var body: some View {
        List {
            if store.items.isEmpty {
                Text(L10n.noPasteboardActivity)
                    .font(AppFont.tips(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
            } else {
                ForEach(store.items) { item in
                    Button {
                        WatchPasteInbox.shared.send(item)
                        sentItemId = item.id
                        WKInterfaceDevice.current().play(.click)
                        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) {
                            if sentItemId == item.id { sentItemId = nil }
                        }
                    } label: {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(item.pasteSearchContent ?? item.pasteAppearItem.text ?? item.pasteAppearItem.url ?? item.type.displayName)
                                .font(AppFont.detailPasteText(scheme))
                                .lineLimit(2)
                            HStack {
                                Text(item.source.isEmpty ? "MichaelClip" : item.source)
                                    .font(AppFont.sidePasteTime(scheme))
                                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                                if sentItemId == item.id {
                                    Spacer()
                                    Text(L10n.sent)
                                        .font(AppFont.sidePasteTime(scheme))
                                        .foregroundStyle(Color.primary(scheme))
                                }
                            }
                        }
                    }
                    .buttonStyle(.plain)
                }
            }
        }
        .listStyle(.carousel)
        .navigationTitle(L10n.pasteboard)
    }
}

// MARK: - Devices

struct WatchDevicesView: View {
    let scheme: ColorScheme
    @StateObject private var bonjour = BonjourService.shared

    var body: some View {
        List {
            Section {
                WatchLocalPairingSection(scheme: scheme)
                if let sync = BonjourService.shared.advertiseError {
                    Text(sync)
                        .font(AppFont.sidePasteTime(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
            }

            if bonjour.discovered.isEmpty {
                Text(L10n.noConnectedDevices)
                    .font(AppFont.tips(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
            } else {
                ForEach(bonjour.discovered) { device in
                    NavigationLink {
                        WatchDeviceDetailView(scheme: scheme, device: device)
                    } label: {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(device.endpoint.endpointInfo.deviceName)
                                .font(AppFont.detailPasteText(scheme))
                            Text(device.endpoint.endpointInfo.platform.name + " : "
                                + String(device.endpoint.endpointInfo.port))
                                .font(AppFont.sidePasteTime(scheme))
                                .foregroundStyle(Color.onSurfaceVariant(scheme))
                        }
                    }
                }
            }
        }
        .listStyle(.carousel)
        .navigationTitle(L10n.devices)
        .onAppear { bonjour.startBrowsing() }
        .onDisappear { bonjour.stopBrowsing() }
    }
}

// MARK: - Device detail

struct WatchDeviceDetailView: View {
    let scheme: ColorScheme
    let device: BonjourService.DiscoveredDevice
    @StateObject private var pairing = PairingClient.shared
    @State private var code = ""
    @State private var result: String?
    @State private var pushing = false

    private var host: String {
        device.resolvedHost ?? device.endpoint.endpointInfo.hostInfoList.first?.hostAddress ?? "127.0.0.1"
    }

    private var port: Int {
        device.endpoint.endpointInfo.port
    }

    var body: some View {
        List {
            Section {
                HStack {
                    Text(L10n.thisDevice)
                    Spacer()
                    Text(DeviceIdentity.deviceName)
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                HStack {
                    Text(L10n.address)
                    Spacer()
                    Text(host + ":" + String(port))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
            }

            Section {
                HStack {
                    Text(L10n.pairingCodePlaceholder)
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                    Spacer()
                    TextField("000000", text: $code)
#if os(iOS)
                        .keyboardType(.numberPad)
#endif
                        .multilineTextAlignment(.trailing)
                        .frame(width: 110)
                }
                Button(L10n.pair) { pair() }
                    .disabled(code.count != 6 || pairing.status == "Trusted")
            }

            Section {
                Button {
                    push()
                } label: {
                    HStack {
                        Image(systemName: "paperplane")
                        Text(L10n.sendLatestPaste)
                    }
                }
                .disabled(pushing || pairing.status != "Trusted")
            }

            if let result {
                Section {
                    Text(result)
                        .font(AppFont.propertyText(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
            }
        }
        .navigationTitle(device.endpoint.endpointInfo.deviceName)
        .navigationBarTitleDisplayMode(.inline)
    }

    private func pair() {
        Task {
            do {
                try await pairing.trust(host: host, port: port, token: code,
                                     peerAppInstanceId: device.endpoint.appInfo.appInstanceId,
                                     peerDeviceId: device.endpoint.endpointInfo.deviceId)
                // peerDeviceId keys the row stably: an address-keyed row
                // cannot be re-matched once the peer moves.
                result = L10n.paired
                KnownPeers.record(KnownPeers.Peer(
                    deviceId: device.endpoint.endpointInfo.deviceId,
                    deviceName: device.endpoint.endpointInfo.deviceName,
                    host: host,
                    port: port,
                    appInstanceId: device.endpoint.appInfo.appInstanceId
                ))
            } catch {
                result = error.localizedDescription
            }
        }
    }

    private func push() {
        guard let latest = PasteStore.shared.items.first else {
            result = L10n.nothingToSend
            return
        }
        pushing = true
        result = nil
        Task {
            do {
                try await SyncClient.pushPaste(latest, host: host, port: port)
                result = L10n.sent
            } catch {
                result = error.localizedDescription
            }
            pushing = false
        }
    }
}

// MARK: - About

struct WatchAboutView: View {
    let scheme: ColorScheme

    var body: some View {
        List {
            Section {
                Text(Brand.name)
                    .font(.system(size: 18, weight: .semibold))
                Text(L10n.version + " " + Brand.versionString)
                    .font(AppFont.sidePasteTime(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                Text(Brand.tagline)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
            }
            Section {
                Text(Brand.copyright)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
            }
        }
        .listStyle(.carousel)
        .navigationTitle(L10n.about)
    }
}


// MARK: - Local pairing code section

struct WatchLocalPairingSection: View {
    let scheme: ColorScheme
    @ObservedObject private var pairingCode = PairingCode.shared

    var body: some View {
        HStack {
            VStack(alignment: .leading, spacing: 2) {
                Text(L10n.yourPairingCode)
                    .font(AppFont.sidePasteTime(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                Text(pairingCode.current.isEmpty ? "------" : pairingCode.current)
                    .font(.system(size: 22, weight: .semibold, design: .monospaced))
                    .foregroundStyle(Color.onSurface(scheme))
            }
            Spacer()
            Button {
                PairingCode.shared.rotate()
            } label: {
                Image(systemName: "arrow.triangle.2.circlepath")
            }
            .buttonStyle(.bordered)
        }
    }
}
