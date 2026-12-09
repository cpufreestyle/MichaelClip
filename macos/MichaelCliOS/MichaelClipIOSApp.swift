import SwiftUI
import UIKit

// MARK: - iOS app, mirrors com.crosspaste.ios (CrossPaste 2.2.0, App Store id 6759998453)
// Navigation follows the App Store screenshots: a bottom tab bar with Pasteboard,
// Devices, Settings, and About, plus a global search entry at the top.

@main
struct MichaelClipIOSApp: App {
    @StateObject private var theme = ThemeStore.shared
    @StateObject private var store = PasteStore.shared
    @StateObject private var watchRelay = WatchRelay.shared

    var body: some Scene {
        WindowGroup {
            ContentView()
                .environmentObject(theme)
                .environmentObject(store)
                .onAppear {
                    AppPaths.ensureAllExist()
                    // A physical watch is only reachable through the paired
                    // phone, so the phone relays every paste over
                    // WatchConnectivity.
                    watchRelay.start()
                }
        }
    }
}

// MARK: - Root tab container, mirrors the iOS navigation graph

struct ContentView: View {
    /// Reads the -tab launch argument once, so the default for
    /// selection can use it.
    private static let initialTabValue: Tab = {
        let args = ProcessInfo.processInfo.arguments
        if let idx = args.firstIndex(of: "-tab"), idx + 1 < args.count {
            return Tab(rawValue: args[idx + 1]) ?? .pasteboard
        }
        return .pasteboard
    }()

    @StateObject private var theme = ThemeStore.shared
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.scenePhase) private var scenePhase
    @State private var selection: Tab = ContentView.initialTabValue

    /// Deep link handler, kept so a URL can also switch tabs.
    private func handleURL(_ url: URL) {
        if let tab = Tab(rawValue: url.host ?? "") { selection = tab }
    }

    /// Switches tabs from a plain button, so the device screen is reachable
    /// without a URL scheme registered in Info.plist.
    private func showTab(_ tab: Tab) { selection = tab }

    private enum Tab: String, CaseIterable, Identifiable {
        case pasteboard = "pasteboard"
        case devices = "devices"
        case settings = "settings"
        case about = "about"

        var id: String { rawValue }

        var title: String {
            switch self {
            case .pasteboard: return L10n.pasteboard
            case .devices: return L10n.devices
            case .settings: return L10n.settings
            case .about: return L10n.about
            }
        }

        var icon: String {
            switch self {
            case .pasteboard: return "list.bullet.rectangle"
            case .devices: return "display.2"
            case .settings: return "gear"
            case .about: return "info.circle"
            }
        }
    }

    private var scheme: ColorScheme { theme.colorScheme ?? colorScheme }

    var body: some View {
        TabView(selection: $selection) {
            NavigationStack {
                IOSPasteboardView(scheme: scheme)
            }
            .tabItem { Label(Tab.pasteboard.title, systemImage: Tab.pasteboard.icon) }
            .tag(Tab.pasteboard)

            NavigationStack {
                IOSDevicesView(scheme: scheme)
            }
            .tabItem { Label(Tab.devices.title, systemImage: Tab.devices.icon) }
            .tag(Tab.devices)

            NavigationStack {
                IOSSettingsView(scheme: scheme)
            }
            .tabItem { Label(Tab.settings.title, systemImage: Tab.settings.icon) }
            .tag(Tab.settings)

            NavigationStack {
                IOSAboutView(scheme: scheme)
            }
            .tabItem { Label(Tab.about.title, systemImage: Tab.about.icon) }
            .tag(Tab.about)
        }
        .tint(Color.important(scheme))
        .onOpenURL(perform: handleURL)
        // The trust records have to survive a restart, otherwise a peer that
        // lost its token cannot recover on its own.
        .task { PairingCode.shared.restoreTrusted() }
        // Record the clipboard as seen so a later check can tell what changed.
        .task { IOSPasteboardService.shared.startListening() }
        // Stop polling in the background: iOS restricts pasteboard reads
        // there, and the timer kept the app awake for no benefit.
        .onChange(of: scenePhase) { phase in
            // Reading the board raises the system paste banner, so the check
            // happens only when the user is actually looking at the app.
            // The service stays armed across the background: a stopped
            // service would make `checkNow` a no-op for the rest of the
            // session, and the user would see the refresh button die.
            if phase == .active {
                IOSPasteboardService.shared.checkNow()
            }
        }
    }
}

// MARK: - Pasteboard list, mirrors the iOS pasteboard screen in the App Store shots

struct IOSPasteboardView: View {
    let scheme: ColorScheme
    @StateObject private var store = PasteStore.shared
    @StateObject private var config = ConfigStore.shared
    @State private var query = ""
    @State private var selectedType: PasteType?

    private var filtered: [PasteData] {
        var items = store.items
        if let selectedType { items = items.filter { $0.type == selectedType } }
        if !query.isEmpty {
            items = items.filter { ($0.pasteSearchContent ?? "").localizedCaseInsensitiveContains(query) }
        }
        return items
    }

    /// One filter capsule. Selected state is carried by colour and
    /// weight rather than a border, matching the macOS chips.
    private func typeChip(_ label: String, selected: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label)
                .font(AppFont.propertyText(scheme))
                .foregroundStyle(selected ? Color.onPrimary(scheme) : Color.onSurfaceVariant(scheme))
                .padding(.horizontal, Spacing.medium)
                .padding(.vertical, Spacing.tiny)
                .background(selected ? Color.primary(scheme) : Color.surfaceContainerLow(scheme))
                .clipShape(Capsule())
        }
        .buttonStyle(.plain)
    }

    var body: some View {
        // Opening a peer from the environment variable replaces the row tap.
        List {
            Section {
                // A segmented control squeezes every label down to an
                // ellipsis once there are more than a few types, so the
                // filters scroll horizontally as capsules instead.
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: Spacing.small) {
                        typeChip(L10n.allTypes, selected: selectedType == nil) {
                            selectedType = nil
                        }
                        ForEach(PasteType.allCases, id: \.self) { type in
                            if type != .invalid {
                                typeChip(type.displayName, selected: selectedType == type) {
                                    selectedType = type
                                }
                            }
                        }
                    }
                    .padding(.vertical, Spacing.tiny)
                }
                .listRowBackground(Color.surfaceContainerLow(scheme))
            }

            if filtered.isEmpty {
                Section {
                    VStack(spacing: Spacing.medium) {
                        Image(systemName: "clipboard")
                            .font(.system(size: 36))
                            .foregroundStyle(Color.onSurfaceVariant(scheme))
                        Text(L10n.noPasteboardActivity)
                            .font(AppFont.tips(scheme))
                            .foregroundStyle(Color.onSurfaceVariant(scheme))
                    }
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, Spacing.xxLarge)
                    .listRowBackground(Color.pasteBackground(scheme))
                }
            } else {
                Section {
                    ForEach(filtered) { item in
                        IOSPasteCard(item: item, scheme: scheme)
                            .listRowBackground(Color.pasteBackground(scheme))
                            .listRowInsets(EdgeInsets(top: 6, leading: 16, bottom: 6, trailing: 16))
                    }
                } header: {
                    HStack {
                        Text("\(filtered.count) items")
                        Spacer()
                        Toggle("", isOn: Binding(
                            get: { config.config.enablePasteboardListening },
                            set: { config.update(\.enablePasteboardListening, $0) }
                        ))
                        .labelsHidden()
                        .toggleStyle(.switch)
                        .scaleEffect(0.8)
                    }
                    // Mirrors the macOS switch, which drives the service
                    // directly. Without this the toggle only wrote a config
                    // value nobody read.
                    .onChange(of: config.config.enablePasteboardListening) { on in
                        IOSPasteboardService.shared.setEnabled(on)
                    }
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
            }
        }
        .listStyle(.insetGrouped)
        .scrollContentBackground(.hidden)
        .background(Color.pasteBackground(scheme))
        .navigationTitle("Pasteboard")
        .searchable(text: $query, placement: .navigationBarDrawer(displayMode: .always), prompt: L10n.searchPasteboard)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button {
                    IOSPasteboardService.shared.checkNow()
                    if let first = store.items.first {
                        WatchRelay.shared.send(first)
                    }
                } label: {
                    Image(systemName: "arrow.clockwise")
                }
                .help(L10n.readClipboardNow)
            }
        }
        .toolbarBackground(Color.topBackground(scheme), for: .navigationBar)
    }
}

private struct IOSPasteCard: View {
    let item: PasteData
    let scheme: ColorScheme

    @State private var justCopied = false

    var body: some View {
        HStack(alignment: .top, spacing: Spacing.small2X) {
            icon
            VStack(alignment: .leading, spacing: Spacing.tiny4X) {
                Text(title)
                    .font(AppFont.detailPasteText(scheme))
                    .foregroundStyle(Color.onSurface(scheme))
                    .lineLimit(3)
                HStack(spacing: Spacing.tiny2X) {
                    Text(meta)
                        .font(AppFont.sidePasteTime(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                    if justCopied {
                        Text(L10n.copied)
                            .font(AppFont.sidePasteTime(scheme))
                            .foregroundStyle(Color.primary(scheme))
                            .transition(.opacity)
                    }
                }
            }
            Spacer(minLength: 0)
            if item.favorite {
                Image(systemName: "star.fill")
                    .font(.system(size: 11))
                    .foregroundStyle(Color.important(scheme))
            }
            if let shareURL = item.pasteAppearItem.firstFileURL {
                ShareLink(item: shareURL) {
                    Image(systemName: "square.and.arrow.up")
                        .font(.system(size: 13))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                .buttonStyle(.plain)
            } else if let shareText = item.pasteAppearItem.text ?? item.pasteAppearItem.url ?? item.pasteSearchContent {
                ShareLink(item: shareText) {
                    Image(systemName: "square.and.arrow.up")
                        .font(.system(size: 13))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.vertical, Spacing.tiny2X)
        .contentShape(Rectangle())
        .onTapGesture {
            copyToClipboard()
        }
    }

    private func copyToClipboard() {
        #if canImport(UIKit) && !os(watchOS)
        let pb = UIPasteboard.general
        IOSPasteboardService.shared.ignoreNextChange()
        if item.type == .image, let url = item.pasteAppearItem.firstFileURL,
           let img = UIImage(contentsOfFile: url.path) {
            pb.image = img
        } else if let text = item.pasteAppearItem.text ?? item.pasteAppearItem.url ?? item.pasteAppearItem.html {
            pb.string = text
        }
        UIImpactFeedbackGenerator(style: .light).impactOccurred()
        withAnimation {
            justCopied = true
        }
        WatchRelay.shared.send(item)
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) {
            withAnimation {
                justCopied = false
            }
        }
        #endif
    }

    private var icon: some View {
        ZStack {
            RoundedRectangle(cornerRadius: CornerRadius.tiny2X, style: .continuous)
                .fill(iconColor.bgColor)
                .frame(width: 36, height: 36)
            #if canImport(UIKit) && !os(watchOS)
            if item.type == .image, let url = item.pasteAppearItem.firstFileURL,
               let uiImage = UIImage(contentsOfFile: url.path) {
                Image(uiImage: uiImage)
                    .resizable()
                    .aspectRatio(contentMode: .fill)
                    .frame(width: 36, height: 36)
                    .clipShape(RoundedRectangle(cornerRadius: CornerRadius.tiny2X, style: .continuous))
            } else {
                Image(systemName: item.type.icon)
                    .foregroundStyle(iconColor.color)
            }
            #else
            Image(systemName: item.type.icon)
                .foregroundStyle(iconColor.color)
            #endif
        }
    }

    private var iconColor: IconColor {
        switch item.type {
        case .text: return IconColor.blue(scheme)
        case .url: return IconColor.cyan(scheme)
        case .html: return IconColor.indigo(scheme)
        case .file: return IconColor.amber(scheme)
        case .image: return IconColor.green(scheme)
        case .rtf: return IconColor.purple(scheme)
        case .color: return IconColor.rose(scheme)
        case .invalid: return IconColor.neutral(scheme)
        }
    }

    private var title: String {
        if let t = item.pasteAppearItem.text { return t }
        if let u = item.pasteAppearItem.url { return u }
        if let h = item.pasteAppearItem.html { return h }
        if let c = item.pasteAppearItem.color { return c }
        if item.type == .image {
            return item.pasteAppearItem.relativePathList?.first?.components(separatedBy: "/").last ?? item.type.displayName
        }
        return item.type.displayName
    }

    private var meta: String {
        "\(item.date.formatted(date: .abbreviated, time: .shortened)) · \(item.source)"
    }
}

// MARK: - Devices list

struct IOSDevicesView: View {
    let scheme: ColorScheme
    @StateObject private var bonjour = BonjourService.shared
    @ObservedObject private var pairingCode = PairingCode.shared

    var body: some View {
        List {
            localPairingSection
            if bonjour.discovered.isEmpty {
                Section {
                    VStack(spacing: Spacing.medium) {
                        Image(systemName: "display.2")
                            .font(.system(size: 36))
                            .foregroundStyle(Color.onSurfaceVariant(scheme))
                        Text(L10n.noConnectedDevices)
                            .font(AppFont.tips(scheme))
                            .foregroundStyle(Color.onSurfaceVariant(scheme))
                    }
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, Spacing.xxLarge)
                    .listRowBackground(Color.pasteBackground(scheme))
                }
            } else {
                Section {
                    ForEach(bonjour.discovered) { device in
                        NavigationLink(value: device) {
                            HStack(spacing: Spacing.small2X) {
                                Image(systemName: "desktopcomputer")
                                    .font(.system(size: 16))
                                    .foregroundStyle(IconColor.blue(scheme).color)
                                    .frame(width: 36, height: 36)
                                    .background(IconColor.blue(scheme).bgColor)
                                    .clipShape(RoundedRectangle(cornerRadius: CornerRadius.tiny2X, style: .continuous))
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(device.endpoint.endpointInfo.deviceName)
                                        .font(AppFont.detailPasteText(scheme))
                                    Text(device.endpoint.endpointInfo.platform.name + " · :"
                                        + String(device.endpoint.endpointInfo.port))
                                        .font(AppFont.sidePasteTime(scheme))
                                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                                }
                                Spacer(minLength: 0)
                                Circle()
                                    .fill(SemanticColorGroup.success(scheme).color)
                                    .frame(width: 8, height: 8)
                            }
                        }
                        .listRowBackground(Color.pasteBackground(scheme))
                    }
                }
            }
        }
        .listStyle(.insetGrouped)
        .scrollContentBackground(.hidden)
        .background(Color.pasteBackground(scheme))
        .navigationTitle("Devices")
        .toolbarBackground(Color.topBackground(scheme), for: .navigationBar)
        .navigationDestination(for: BonjourService.DiscoveredDevice.self) { device in
            IOSDeviceDetailView(scheme: scheme, device: device)
        }
        .onAppear {
            bonjour.startBrowsing()
        }
        .onDisappear { bonjour.stopBrowsing() }
    }

    private var localPairingSection: some View {
        Section {
            HStack {
                VStack(alignment: .leading, spacing: 4) {
                    Text(L10n.yourPairingCode)
                        .font(AppFont.propertyText(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                    Text(pairingCode.current)
                        .font(.system(size: 22, weight: .semibold, design: .monospaced))
                        .foregroundStyle(Color.onSurface(scheme))
                }
                Spacer()
                Button {
                    pairingCode.rotate()
                } label: {
                    Image(systemName: "arrow.triangle.2.circlepath")
                        .font(.system(size: 16))
                }
                .buttonStyle(.borderless)
            }
            .listRowBackground(Color.pasteBackground(scheme))
        }
    }
}

// MARK: - Settings, mirrors the iOS settings screen from the App Store shots

struct IOSSettingsView: View {
    let scheme: ColorScheme
    @StateObject private var theme = ThemeStore.shared
    @StateObject private var config = ConfigStore.shared

    var body: some View {
        List {
            Section {
                Picker("Theme", selection: $theme.mode) {
                    ForEach(ThemeMode.allCases) { mode in
                        Text(mode.displayName).tag(mode)
                    }
                }
                .listRowBackground(Color.surfaceContainerLow(scheme))
            } header: {
                Text(L10n.settingsAppearance)
            }

            Section {
                settingsRow(L10n.pasteboardListening, binding: Binding(
                    get: { config.config.enablePasteboardListening },
                    set: { config.update(\.enablePasteboardListening, $0) }))
                    .onChange(of: config.config.enablePasteboardListening) { on in
                        IOSPasteboardService.shared.setEnabled(on)
                    }
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow(L10n.enableSyncText, binding: Binding(
                    get: { config.config.enableSyncText },
                    set: { config.config.enableSyncText = $0 }))
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow(L10n.enableSyncImage, binding: Binding(
                    get: { config.config.enableSyncImage },
                    set: { config.config.enableSyncImage = $0 }))
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow(L10n.enableSyncFile, binding: Binding(
                    get: { config.config.enableSyncFile },
                    set: { config.config.enableSyncFile = $0 }))
            } header: {
                Text(L10n.settingsPasteboard)
            }

            Section {
                HStack {
                    Text(L10n.port)
                    Spacer()
                    Text("\(config.config.port)")
                        .font(AppFont.numberText(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                .listRowBackground(Color.surfaceContainerLow(scheme))
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow(L10n.enableEncryptSync, binding: Binding(
                    get: { config.config.enableEncryptSync },
                    set: { config.config.enableEncryptSync = $0 }))
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow(L10n.enableDiscovery, binding: Binding(
                    get: { config.config.enableDiscovery },
                    set: { config.config.enableDiscovery = $0 }))
            } header: {
                Text(L10n.settingsNetwork)
            }

            Section {
                HStack {
                    Text(L10n.version)
                    Spacer()
                    Text("2.2.0")
                        .font(AppFont.propertyText(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                .listRowBackground(Color.surfaceContainerLow(scheme))
            } header: {
                Text(L10n.baseInfo)
            }
        }
        .listStyle(.insetGrouped)
        .scrollContentBackground(.hidden)
        .background(Color.pasteBackground(scheme))
        .navigationTitle("Settings")
        .toolbarBackground(Color.topBackground(scheme), for: .navigationBar)
    }

    private func settingsRow(_ title: String, binding: Binding<Bool>) -> some View {
        Toggle(title, isOn: binding)
            .font(AppFont.detailPasteText(scheme))
            .listRowBackground(Color.surfaceContainerLow(scheme))
    }
}

// MARK: - About

struct IOSAboutView: View {
    let scheme: ColorScheme

    var body: some View {
        List {
            Section {
                HStack(spacing: Spacing.medium) {
                    Image(systemName: "appclip")
                        .font(.system(size: 44))
                        .foregroundStyle(Color.important(scheme))
                    VStack(alignment: .leading, spacing: 2) {
                        Text(Brand.name)
                            .font(.system(size: 18, weight: .semibold))
                        Text(L10n.version + " 2.2.0 (2544)")
                            .font(AppFont.sidePasteTime(scheme))
                            .foregroundStyle(Color.onSurfaceVariant(scheme))
                    }
                }
                .listRowBackground(Color.surfaceContainerLow(scheme))
            }

            Section {
                Link(destination: URL(string: Brand.homepage)!) {
                    HStack {
                        Text(L10n.homeUrl)
                        Spacer()
                        Image(systemName: "arrow.up.right.square")
                            .font(.system(size: 12))
                            .foregroundStyle(Color.onSurfaceVariant(scheme))
                    }
                }
                .listRowBackground(Color.surfaceContainerLow(scheme))
                Divider().overlay(Color.outlineVariant(scheme))
                Link(destination: URL(string: Brand.issues)!) {
                    HStack {
                        Text(L10n.issueTracker)
                        Spacer()
                        Image(systemName: "arrow.up.right.square")
                            .font(.system(size: 12))
                            .foregroundStyle(Color.onSurfaceVariant(scheme))
                    }
                }
                .listRowBackground(Color.surfaceContainerLow(scheme))
            }

            Section {
                Text(Brand.copyright)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                    .listRowBackground(Color.surfaceContainerLow(scheme))
            } header: {
                Text(L10n.copyright)
            } footer: {
                Text(Brand.tagline)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
            }
        }
        .listStyle(.insetGrouped)
        .scrollContentBackground(.hidden)
        .background(Color.pasteBackground(scheme))
        .navigationTitle("About")
        .toolbarBackground(Color.topBackground(scheme), for: .navigationBar)
    }
}


// MARK: - Device detail, mirrors the macOS device card
// Pairs with the peer by submitting the code shown on its own screen, then
// pushes the newest local paste to it.
struct IOSDeviceDetailView: View {
    let scheme: ColorScheme
    let device: BonjourService.DiscoveredDevice
    @StateObject private var pairing = PairingClient.shared
    @State private var code = ""
    @State private var result: String?
    @State private var pushing = false

    private var host: String {
        device.resolvedHost ?? device.endpoint.endpointInfo.pickBestHost() ?? "127.0.0.1"
    }

    private var port: Int {
        device.endpoint.endpointInfo.port
    }

    var body: some View {
        Form {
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
            } header: {
                Text(device.endpoint.endpointInfo.deviceName)
            }

            Section {
                HStack {
                    Text(L10n.pairingCodePlaceholder)
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                    Spacer()
                    TextField("000000", text: $code)
                        .keyboardType(.numberPad)
                        .multilineTextAlignment(.trailing)
                        .frame(width: 120)
                }
                Button(L10n.pair) {
                    pair()
                }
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
                result = L10n.paired
                // Remember the address so the peer stays reachable when
                // discovery is not.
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
