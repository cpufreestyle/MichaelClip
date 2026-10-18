import SwiftUI
import UIKit

// MARK: - iOS app, mirrors com.crosspaste.ios (CrossPaste 2.2.0, App Store id 6759998453)
// Navigation follows the App Store screenshots: a bottom tab bar with Pasteboard,
// Devices, Settings, and About, plus a global search entry at the top.

@main
struct MichaelClipIOSApp: App {
    @StateObject private var theme = ThemeStore.shared
    @StateObject private var store = PasteStore.shared

    var body: some Scene {
        WindowGroup {
            ContentView()
                .environmentObject(theme)
                .environmentObject(store)
                .onAppear {
                    AppPaths.ensureAllExist()
                }
        }
    }
}

// MARK: - Root tab container, mirrors the iOS navigation graph

struct ContentView: View {
    @StateObject private var theme = ThemeStore.shared
    @Environment(\.colorScheme) private var colorScheme
    @State private var selection: Tab = .pasteboard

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

    var body: some View {
        List {
            Section {
                Picker("", selection: $selectedType) {
                    Text(L10n.allTypes).tag(PasteType?.none)
                    ForEach(PasteType.allCases, id: \.self) { type in
                        if type != .invalid {
                            Text(type.displayName).tag(PasteType?.some(type))
                        }
                    }
                }
                .pickerStyle(.segmented)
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
        .toolbarBackground(Color.topBackground(scheme), for: .navigationBar)
    }
}

private struct IOSPasteCard: View {
    let item: PasteData
    let scheme: ColorScheme

    var body: some View {
        HStack(alignment: .top, spacing: Spacing.small2X) {
            icon
            VStack(alignment: .leading, spacing: Spacing.tiny4X) {
                Text(title)
                    .font(AppFont.detailPasteText(scheme))
                    .foregroundStyle(Color.onSurface(scheme))
                    .lineLimit(3)
                Text(meta)
                    .font(AppFont.sidePasteTime(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
            }
            Spacer(minLength: 0)
            if item.favorite {
                Image(systemName: "star.fill")
                    .font(.system(size: 11))
                    .foregroundStyle(Color.important(scheme))
            }
        }
        .padding(.vertical, Spacing.tiny2X)
        .contentShape(Rectangle())
    }

    private var icon: some View {
        ZStack {
            RoundedRectangle(cornerRadius: CornerRadius.tiny2X, style: .continuous)
                .fill(iconColor.bgColor)
                .frame(width: 36, height: 36)
            Image(systemName: item.type.icon)
                .foregroundStyle(iconColor.color)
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
        return item.type.displayName
    }

    private var meta: String {
        "\(item.date.formatted(date: .abbreviated, time: .shortened)) · \(item.source)"
    }
}

// MARK: - Devices list

struct IOSDevicesView: View {
    let scheme: ColorScheme
    @State private var devices: [SyncDevice] = []

    var body: some View {
        List {
            if devices.isEmpty {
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
                    ForEach(devices) { device in
                        HStack(spacing: Spacing.small2X) {
                            Image(systemName: "desktopcomputer")
                                .font(.system(size: 16))
                                .foregroundStyle(IconColor.blue(scheme).color)
                                .frame(width: 36, height: 36)
                                .background(IconColor.blue(scheme).bgColor)
                                .clipShape(RoundedRectangle(cornerRadius: CornerRadius.tiny2X, style: .continuous))
                            VStack(alignment: .leading, spacing: 2) {
                                Text(device.deviceName)
                                    .font(AppFont.detailPasteText(scheme))
                                Text("\(device.platformName) · :\(device.port)")
                                    .font(AppFont.sidePasteTime(scheme))
                                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                            }
                            Spacer(minLength: 0)
                            Circle()
                                .fill(device.connectState == 1 ? SemanticColorGroup.success(scheme).color : SemanticColorGroup.neutral(scheme).color)
                                .frame(width: 8, height: 8)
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
                settingsRow("pasteboard_listening", binding: Binding(
                    get: { config.config.enablePasteboardListening },
                    set: { config.update(\.enablePasteboardListening, $0) }))
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow("enableSyncText", binding: Binding(
                    get: { config.config.enableSyncText },
                    set: { config.config.enableSyncText = $0 }))
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow("enableSyncImage", binding: Binding(
                    get: { config.config.enableSyncImage },
                    set: { config.config.enableSyncImage = $0 }))
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow("enableSyncFile", binding: Binding(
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
                settingsRow("enableEncryptSync", binding: Binding(
                    get: { config.config.enableEncryptSync },
                    set: { config.config.enableEncryptSync = $0 }))
                Divider().overlay(Color.outlineVariant(scheme))
                settingsRow("enableDiscovery", binding: Binding(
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

