import SwiftUI
import UniformTypeIdentifiers

// MARK: - Settings screens, mirrors com.crosspaste.ui.settings.*
// Uses NavigationSplitView so the sidebar/detail split behaves like a real
// macOS two-pane settings window and never collapses when resized.

struct SettingsContentView: View {
    let scheme: ColorScheme
    @State private var selection: SettingSection = .appearance

    private enum SettingSection: String, CaseIterable, Identifiable {
        case appearance = "appearance"
        case pasteboard = "pasteboard"
        case storage = "storage"
        case network = "network"
        case shortcut = "shortcut"
        case extensionSection = "command"
        case support = "support"
        var id: String { rawValue }

        var title: String {
            switch self {
            case .appearance: return L10n.settingsAppearance
            case .pasteboard: return L10n.settingsPasteboard
            case .storage: return L10n.settingsStorage
            case .network: return L10n.settingsNetwork
            case .shortcut: return L10n.settingsShortcut
            case .extensionSection: return L10n.settingsCli
            case .support: return L10n.settingsSupport
            }
        }

        var icon: String {
            switch self {
            case .appearance: return "paintbrush"
            case .pasteboard: return "clipboard"
            case .storage: return "externaldrive"
            case .network: return "network"
            case .shortcut: return "command"
            case .extensionSection: return "terminal"
            case .support: return "cup.and.saucer"
            }
        }

        var subtitle: String {
            switch self {
            case .appearance: return L10n.settingsAppearanceDesc
            case .pasteboard: return L10n.settingsPasteboardDesc
            case .storage: return L10n.settingsStorageDesc
            case .network: return L10n.settingsNetworkDesc
            case .shortcut: return L10n.settingsShortcutDesc
            case .extensionSection: return L10n.settingsCliDesc
            case .support: return L10n.settingsSupportDesc
            }
        }
    }

    var body: some View {
        HStack(spacing: 0) {
            sectionList
                .frame(width: 220)
                .frame(maxHeight: .infinity)
                .background(Color.menuBackground(scheme))
            Divider().overlay(Color.outlineVariant(scheme))
            detailView
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Color.pasteBackground(scheme))
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var sectionList: some View {
        ScrollView {
            // A plain VStack, not LazyVStack: with only six rows the lazy
            // variant measures to zero height inside an unbounded ScrollView
            // and every row but the first collapses.
            VStack(spacing: Spacing.tiny2X) {
                ForEach(SettingSection.allCases) { section in
                    Button {
                        selection = section
                    } label: {
                        HStack(spacing: Spacing.small) {
                            Image(systemName: section.icon)
                                .font(.system(size: 14, weight: .regular))
                                .foregroundStyle(selection == section ? Color.onPrimaryContainer(scheme) : Color.onSurface(scheme))
                                .frame(width: 20, alignment: .center)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(section.title)
                                    .font(AppFont.settingsItemTitle(scheme))
                                    .lineLimit(1)
                                    .minimumScaleFactor(0.8)
                                Text(section.subtitle)
                                    .font(AppFont.propertyText(scheme))
                                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                                    .lineLimit(1)
                            }
                            Spacer(minLength: 0)
                        }
                        .foregroundStyle(selection == section ? Color.onPrimaryContainer(scheme) : Color.onSurface(scheme))
                        .padding(.horizontal, Spacing.small)
                        .padding(.vertical, Spacing.small)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(
                            RoundedRectangle(cornerRadius: CornerRadius.tiny2X, style: .continuous)
                                .fill(selection == section ? Color.selectedMenuBackground(scheme) : Color.clear)
                        )
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, Spacing.tiny2X)
        }
        .padding(.vertical, Spacing.small)
    }

    @ViewBuilder
    private var detailView: some View {
        switch selection {
        case .appearance: AppearanceSettingsDetail(scheme: scheme)
        case .pasteboard: PasteboardSettingsDetail(scheme: scheme)
        case .storage: StorageSettingsDetail(scheme: scheme)
        case .network: NetworkSettingsDetail(scheme: scheme)
        case .shortcut: ShortcutKeysDetail(scheme: scheme)
        case .extensionSection: CliToolDetail(scheme: scheme)
        case .support: SupportDetail(scheme: scheme)
        }
    }
}

// MARK: - Shared row, mirrors Settings_desktop.kt

struct SettingsRow<Content: View>: View {
    let title: String
    let subtitle: String?
    let scheme: ColorScheme
    @ViewBuilder var content: Content

    var body: some View {
        HStack(alignment: .center, spacing: Spacing.medium) {
            // The title keeps only what it needs; everything else goes to the
            // control. A Spacer here would compete with the control for the
            // same width and clip segmented pickers.
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(AppFont.settingsItemTitle(scheme))
                    .lineLimit(1)
                    .truncationMode(.tail)
                if let subtitle {
                    Text(subtitle)
                        .font(AppFont.propertyText(scheme))
                        .lineLimit(1)
                        .truncationMode(.tail)
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
            }
            .layoutPriority(0)
            content
                .layoutPriority(1)
                .frame(maxWidth: .infinity, alignment: .trailing)
        }
        .padding(.horizontal, Spacing.large2X)
        .padding(.vertical, Spacing.small)
        .frame(minHeight: 44)
    }
}



// MARK: - Appearance

struct AppearanceSettingsDetail: View {
    let scheme: ColorScheme
    @StateObject private var theme = ThemeStore.shared
    @StateObject private var language = LanguageStore.shared
    @StateObject private var config = ConfigStore.shared

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                SettingsRow(title: L10n.theme, subtitle: nil, scheme: scheme) {
                    Picker("", selection: $theme.mode) {
                        ForEach(ThemeMode.allCases) { mode in
                            Text(mode.displayName).tag(mode)
                        }
                    }
                    .pickerStyle(.segmented)
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.language, subtitle: nil, scheme: scheme) {
                    Picker("", selection: $language.language) {
                        ForEach(AppLanguage.allCases) { mode in
                            Text(mode.displayName).tag(mode)
                        }
                    }
                    .pickerStyle(.segmented)
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.searchWindowHeight, subtitle: nil, scheme: scheme) {
                    HStack(spacing: Spacing.small) {
                        Slider(value: Binding(
                            get: { Double(config.config.searchWindowHeight) },
                            set: { config.config.searchWindowHeight = Int($0) }
                        ), in: 250...420, step: 1)
                        Text("\(config.config.searchWindowHeight)")
                            .font(AppFont.numberText(scheme))
                            .frame(minWidth: 44, alignment: .trailing)
                    }
                    .frame(maxWidth: 320)
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.showDockIcon, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.showDockIcon },
                        set: {
                            config.config.showDockIcon = $0
                            // 立即套用：切换 Dock 图标可见性
                            AppDelegate.shared?.applyActivationPolicy()
                        }
                    ))
                    .toggleStyle(.switch)
                    .labelsHidden()
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.enableUrlPreview, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.enableUrlPreview },
                        set: { config.config.enableUrlPreview = $0 }
                    ))
                    .toggleStyle(.switch)
                    .labelsHidden()
                }
            }
            .padding(.vertical, Spacing.small)
        }
    }
}

// MARK: - Pasteboard

struct PasteboardSettingsDetail: View {
    let scheme: ColorScheme
    @StateObject private var config = ConfigStore.shared

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                SettingsRow(title: L10n.pasteboardListening, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.enablePasteboardListening },
                        set: { config.update(\.enablePasteboardListening, $0) }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.pastePrimaryTypeOnly, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.pastePrimaryTypeOnly },
                        set: { config.config.pastePrimaryTypeOnly = $0 }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.maxNonFilePasteSize, subtitle: "maxNonFilePasteSize", scheme: scheme) {
                    Stepper(value: Binding(
                        get: { Int(config.config.maxNonFilePasteSize) },
                        set: { config.config.maxNonFilePasteSize = Int64($0) }
                    ), in: 1...64) {
                        Text("\(config.config.maxNonFilePasteSize) MB")
                            .font(AppFont.numberText(scheme))
                    }
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.enableSoundEffect, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.enableSoundEffect },
                        set: { config.config.enableSoundEffect = $0 }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.enableSyncText, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.enableSyncText },
                        set: { config.config.enableSyncText = $0 }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
            }
            .padding(.vertical, Spacing.small)
        }
    }
}

// MARK: - Storage

struct StorageSettingsDetail: View {
    let scheme: ColorScheme
    @StateObject private var config = ConfigStore.shared

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                SettingsRow(title: L10n.useDefaultStoragePath, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.useDefaultStoragePath },
                        set: { config.config.useDefaultStoragePath = $0 }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.storagePath, subtitle: AppPaths.userData.path, scheme: scheme) {
                    Text(AppPaths.userData.lastPathComponent)
                        .font(AppFont.storePath(false))
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.maxStorage, subtitle: "maxStorage", scheme: scheme) {
                    Stepper(value: Binding(
                        get: { Int(config.config.maxStorage) },
                        set: { config.config.maxStorage = Int64($0) }
                    ), in: 128...16384, step: 128) {
                        Text("\(config.config.maxStorage) MB")
                            .font(AppFont.numberText(scheme))
                    }
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.enableExpirationCleanup, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.enableExpirationCleanup },
                        set: { config.config.enableExpirationCleanup = $0 }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.cleanupPercentage, subtitle: nil, scheme: scheme) {
                    Text("\(config.config.cleanupPercentage)%")
                        .font(AppFont.numberText(scheme))
                }
            }
            .padding(.vertical, Spacing.small)
        }
    }
}

// MARK: - Network

struct NetworkSettingsDetail: View {
    let scheme: ColorScheme
    @StateObject private var config = ConfigStore.shared

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                SettingsRow(title: L10n.port, subtitle: L10n.portAuto, scheme: scheme) {
                    Text("\(config.config.port)")
                        .font(AppFont.numberText(scheme))
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.enableDiscovery, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.enableDiscovery },
                        set: { config.config.enableDiscovery = $0 }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.enableEncryptSync, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.enableEncryptSync },
                        set: { config.config.enableEncryptSync = $0 }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.blacklist, subtitle: nil, scheme: scheme) {
                    Text(config.config.blacklist)
                        .font(AppFont.storePath(false))
                        .lineLimit(1)
                        .truncationMode(.tail)
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                Divider().overlay(Color.outlineVariant(scheme))
                SettingsRow(title: L10n.useManualProxy, subtitle: nil, scheme: scheme) {
                    Toggle("", isOn: Binding(
                        get: { config.config.useManualProxy },
                        set: { config.config.useManualProxy = $0 }
                    ))
                    .toggleStyle(.switch).labelsHidden()
                }
                if config.config.useManualProxy {
                    Divider().overlay(Color.outlineVariant(scheme))
                    SettingsRow(title: L10n.proxyHost, subtitle: nil, scheme: scheme) {
                        TextField("", text: Binding(
                            get: { config.config.proxyHost },
                            set: { config.config.proxyHost = $0 }
                        ))
                        .textFieldStyle(.roundedBorder)
                        .frame(maxWidth: 160)
                    }
                    Divider().overlay(Color.outlineVariant(scheme))
                    SettingsRow(title: L10n.proxyPort, subtitle: nil, scheme: scheme) {
                        TextField("", text: Binding(
                            get: { config.config.proxyPort },
                            set: { config.config.proxyPort = $0 }
                        ))
                        .textFieldStyle(.roundedBorder)
                        .frame(maxWidth: 80)
                    }
                }
            }
            .padding(.vertical, Spacing.small)
        }
    }
}

// MARK: - Shortcut keys

struct ShortcutKeysDetail: View {
    let scheme: ColorScheme

    private let shortcuts: [(String, String)] = [
        (L10n.showMain, "\u{2325}\u{2318}S"),
        (L10n.showSearch, "\u{2325}\u{2318}O"),
        (L10n.pasteAction, "\u{2325}\u{2318}/"),
        (L10n.hideWindow, "Esc"),
    ]

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                ForEach(shortcuts, id: \.0) { key, value in
                    SettingsRow(title: key, subtitle: nil, scheme: scheme) {
                        Text(value)
                            .font(AppFont.numberText(scheme))
                            .padding(.horizontal, Spacing.small)
                            .padding(.vertical, Spacing.tiny2X)
                            .background(Color.surfaceVariant(scheme))
                            .clipShape(RoundedRectangle(cornerRadius: CornerRadius.tiny, style: .continuous))
                    }
                    Divider().overlay(Color.outlineVariant(scheme))
                }
            }
            .padding(.vertical, Spacing.small)
        }
    }
}

// MARK: - CLI tool

struct CliToolDetail: View {
    let scheme: ColorScheme
    @AppStorage("mc.cliInstalled") private var installed = false
    @State private var statusDetail: String = ""

    private static let scriptURL: URL = {
        AppPaths.userData.appendingPathComponent("mclip")
    }()

    var body: some View {
        VStack(spacing: Spacing.medium) {
            Image(systemName: "terminal")
                .font(.system(size: 36))
                .foregroundStyle(installed ? SemanticColorGroup.success(scheme).color : Color.onSurfaceVariant(scheme))
            Text(installed ? L10n.installed : L10n.notInstalled)
                .font(AppFont.emptyScreenTips(scheme))
                .foregroundStyle(Color.onSurface(scheme))
            Text(L10n.cliReadyDesc)
                .font(AppFont.propertyText(scheme))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
                .multilineTextAlignment(.center)
            if !statusDetail.isEmpty {
                Text(statusDetail)
                    .font(AppFont.storePath(false))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                    .textSelection(.enabled)
            }
            Button(installed ? L10n.uninstall : L10n.install) {
                if installed {
                    uninstallCli()
                } else {
                    installCli()
                }
            }
            .buttonStyle(.borderedProminent)
        }
        .padding(Spacing.large2X)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .onAppear {
            if FileManager.default.fileExists(atPath: Self.scriptURL.path) {
                installed = true
                statusDetail = Self.scriptURL.path
            }
        }
    }

    private func installCli() {
        AppPaths.ensureAllExist()
        let script = """
        #!/bin/sh
        PORT=13129
        case "$1" in
          copy)
            shift
            TEXT="$*"
            printf "%s" "$TEXT" | pbcopy
            echo "Copied to clipboard"
            ;;
          paste)
            pbpaste
            ;;
          code)
            curl -s "http://127.0.0.1:${PORT}/sync/showPairingCode"
            echo ""
            ;;
          info)
            curl -s "http://127.0.0.1:${PORT}/sync/syncInfo"
            echo ""
            ;;
          *)
            echo "Usage: mclip [copy <text> | paste | code | info]"
            ;;
        esac
        """
        do {
            try script.write(to: Self.scriptURL, atomically: true, encoding: .utf8)
            try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: Self.scriptURL.path)
            installed = true
            statusDetail = Self.scriptURL.path
        } catch {
            statusDetail = error.localizedDescription
        }
    }

    private func uninstallCli() {
        try? FileManager.default.removeItem(at: Self.scriptURL)
        installed = false
        statusDetail = ""
    }
}

// MARK: - Support

/// A tip jar, deliberately dumb: one static image the user picks, stored in
/// the app's own data folder. No payment SDK, no network call, nothing that
/// resembles a purchase flow.
struct SupportDetail: View {
    let scheme: ColorScheme
    @State private var qrImage: NSImage?
    @State private var isImporting = false
    @State private var importError: String?

    /// NSImage sniffs the container, so the extension only has to be stable.
    private static let fileName = "alipay-qr.png"

    private var storedURL: URL {
        AppPaths.userData.appendingPathComponent(Self.fileName)
    }

    var body: some View {
        ScrollView {
            VStack(spacing: Spacing.large) {
                VStack(spacing: Spacing.tiny2X) {
                    Text(L10n.supportTitle)
                        .font(AppFont.settingsItemTitle(scheme))
                        .foregroundStyle(Color.onSurface(scheme))
                    Text(L10n.supportBody)
                        .font(AppFont.propertyText(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                        .multilineTextAlignment(.center)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .padding(.horizontal, Spacing.xLarge)

                qrCard

                Button(qrImage == nil ? L10n.supportChooseImage : L10n.supportReplaceImage) {
                    isImporting = true
                }
                .buttonStyle(.bordered)

                if let importError {
                    Text(importError)
                        .font(AppFont.propertyText(scheme))
                        .foregroundStyle(.red)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, Spacing.xLarge)
                }

                Text(L10n.supportHint)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                    .multilineTextAlignment(.center)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, Spacing.xLarge)
            }
            .frame(maxWidth: .infinity)
            .padding(.vertical, Spacing.xLarge)
        }
        .onAppear(perform: loadStored)
        .fileImporter(isPresented: $isImporting,
                      allowedContentTypes: [.png, .jpeg, .image],
                      allowsMultipleSelection: false) { result in
            handleImport(result)
        }
    }

    @ViewBuilder
    private var qrCard: some View {
        if let qrImage {
            Image(nsImage: qrImage)
                .resizable()
                .interpolation(.high)
                .aspectRatio(contentMode: .fit)
                .frame(width: 200, height: 200)
                .padding(Spacing.medium)
                // A scan needs a white quiet zone whatever the app theme is,
                // so this card stays white in light and dark alike.
                .background(Color.white)
                .clipShape(RoundedRectangle(cornerRadius: CornerRadius.medium, style: .continuous))
        } else {
            VStack(spacing: Spacing.tiny) {
                Image(systemName: "qrcode")
                    .font(.system(size: 32, weight: .light))
                Text(L10n.supportMissingTitle)
                    .font(AppFont.settingsItemTitle(scheme))
                Text(L10n.supportMissingBody)
                    .font(AppFont.propertyText(scheme))
                    .multilineTextAlignment(.center)
                    .frame(maxWidth: 200)
            }
            .foregroundStyle(Color.onSurfaceVariant(scheme))
            .frame(width: 200, height: 200)
            .overlay(
                RoundedRectangle(cornerRadius: CornerRadius.medium, style: .continuous)
                    .strokeBorder(Color.outlineVariant(scheme),
                                  style: StrokeStyle(lineWidth: 1, dash: [5, 4]))
            )
        }
    }

    private func loadStored() {
        qrImage = NSImage(contentsOf: storedURL)
    }

    private func handleImport(_ result: Result<[URL], Error>) {
        switch result {
        case .success(let urls):
            guard let source = urls.first else { return }
            // The panel hands back a security-scoped URL; reading it needs the
            // explicit start/stop pair or the copy fails.
            let scoped = source.startAccessingSecurityScopedResource()
            defer { if scoped { source.stopAccessingSecurityScopedResource() } }
            do {
                let data = try Data(contentsOf: source)
                guard let image = NSImage(data: data),
                      let tiff = image.tiffRepresentation,
                      let rep = NSBitmapImageRep(data: tiff),
                      let png = rep.representation(using: .png, properties: [:]) else {
                    importError = L10n.supportImportFailed
                    return
                }
                AppPaths.ensureAllExist()
                try png.write(to: storedURL, options: .atomic)
                importError = nil
                loadStored()
            } catch {
                importError = error.localizedDescription
            }
        case .failure(let error):
            importError = error.localizedDescription
        }
    }
}

