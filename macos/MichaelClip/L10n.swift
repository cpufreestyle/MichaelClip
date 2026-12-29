import SwiftUI

// MARK: - Localisation, mirrors com.crosspaste.i18n.DesktopGlobalCopywriter
// Ships Simplified Chinese and English. The selected language is persisted and
// drives every user-visible string through the L10n accessors.

enum AppLanguage: String, CaseIterable, Identifiable {
    case system = "system"
    case english = "en"
    case simplifiedChinese = "zh-Hans"

    var id: String { rawValue }

    var displayName: String {
        switch self {
        case .system: return "Follow System"
        case .english: return "English"
        case .simplifiedChinese: return "简体中文"
        }
    }

    /// Resolves .system against the device language.
    var resolvedCode: String {
        switch self {
        case .system:
            let preferred = Locale.preferredLanguages.first ?? "en"
            return preferred.hasPrefix("zh") ? "zh-Hans" : "en"
        case .english, .simplifiedChinese:
            return rawValue
        }
    }
}

final class LanguageStore: ObservableObject {
    static let shared = LanguageStore()

    @Published var language: AppLanguage {
        didSet { persist() }
    }

    private init() {
        if let raw = UserDefaults.standard.string(forKey: "mc.language"),
           let stored = AppLanguage(rawValue: raw) {
            language = stored
        } else {
            language = .system
        }
    }

    private func persist() {
        UserDefaults.standard.set(language.rawValue, forKey: "mc.language")
    }
}

// MARK: - String catalogue

enum L10n {
    private static var code: String {
        LanguageStore.shared.language.resolvedCode
    }

    private static var isChinese: Bool { code.hasPrefix("zh") }

    static func tr(_ en: String, _ zh: String) -> String {
        isChinese ? zh : en
    }

    static var appName: String { "MichaelClip" }

    static var pasteboard: String { tr("Pasteboard", "粘贴板") }
    static var devices: String { tr("Devices", "设备") }
    static var settings: String { tr("Settings", "设置") }
    static var share: String { tr("Share", "分享") }
    static var about: String { tr("About", "关于") }
    static var author: String { tr("Developed by", "制作作者：") }
    static var searchPasteboard: String { tr("Search Pasteboard", "搜索粘贴板") }
    static var pasteboardListening: String { tr("Clipboard Listening", "剪贴板监听") }
    static var allTypes: String { tr("All Types", "全部类型") }
    static var noPasteboardActivity: String { tr("No pasteboard activity detected yet", "暂无剪贴板活动") }
    static var unknownSource: String { tr("unknown", "未知") }
    static var typeText: String { tr("Text", "文本") }
    static var typeUrl: String { tr("Link", "链接") }
    static var typeHtml: String { tr("Html", "网页") }
    static var typeFile: String { tr("File", "文件") }
    static var typeImage: String { tr("Image", "图片") }
    static var typeRtf: String { tr("Rich Text", "富文本") }
    static var typeColor: String { tr("Color", "颜色") }
    static var thisDevice: String { tr("This device", "本机") }
    static var mdnsAdvertising: String { tr("advertising", "广播中") }
    static var mdnsNotStarted: String { tr("not started", "未启动") }
    static var noDevicesFound: String { tr("No devices found yet", "未发现设备") }
    static var discoveryHint: String { tr("Discovery needs local-network access. Grant it in System Settings > Privacy & Security > Local Network > MichaelClip, then other MichaelClip devices on this network appear here automatically.", "设备发现需要本地网络权限。请在 系统设置 > 隐私与安全性 > 本地网络 中允许 MichaelClip，随后同一网络内运行 MichaelClip 的设备会自动出现在这里。") }
    static var browsing: String { tr("Browsing", "正在浏览") }
    static var foundCount: String { tr("found", "发现") }
    static var noConnectedDevices: String { tr("No Connected Devices", "无已连接设备") }
    static var listeningOn: String { tr("Listening on", "监听端口") }
    static var stopped: String { tr("Stopped", "已停止") }
    static var pair: String { tr("Pair", "配对") }
    static var pairing: String { tr("Pairing…", "配对中…") }
    static var pairUnreachable: String {
        tr("Pairing failed: device unreachable (check its firewall / sync service)",
           "配对失败：无法连接该设备（检查对方防火墙/同步服务）")
    }
    static var pairRejected: String {
        tr("Pairing failed: code rejected or expired", "配对失败：配对码被拒绝或已过期")
    }
    static var yourPairingCode: String { tr("Your pairing code", "本机配对码") }
    static var rotateCode: String { tr("New code", "换一个") }
    static var sending: String { tr("Sending…", "发送中…") }
    static var sendLatestPaste: String { tr("Send latest paste", "发送最新粘贴") }
    static var sent: String { tr("Sent", "已发送") }
    static var nothingToSend: String { tr("Nothing to send", "无可发送内容") }
    static var syncNotPairedHere: String {
        tr("That device does not trust this Mac. Pair again from here.",
           "该设备不信任本机，请在双方都打开界面后从本机重新配对一次")
    }
    static var syncUnreachable: String {
        tr("Last copy did not reach this device.", "上次复制未送达该设备")
    }
    static var pairingCodePlaceholder: String { tr("6-digit code", "6 位配对码") }
    static var pairedDevices: String { tr("Paired devices", "已配对设备") }
    static var copied: String { tr("Copied", "已复制") }
    static var readClipboardNow: String { tr("Read clipboard now", "立即读取剪贴板") }
    static var address: String { tr("Address", "地址") }
    static var paired: String { tr("Paired", "已配对") }
    static var searchNearby: String { tr("Search for nearby devices", "搜索附近设备") }
    static var restartSync: String { tr("Restart sync service and mDNS advertising", "重启同步服务与广播") }
    static var diagnose: String { tr("Diagnose", "诊断") }
    static var diagnosing: String { tr("Diagnosing…", "诊断中…") }
    static var viewLog: String { tr("View diagnostic log", "查看诊断日志") }
    static var copyReport: String { tr("Copy report", "复制报告") }
    static var clearLog: String { tr("Clear log", "清空日志") }
    static var diagnosticLog: String { tr("Diagnostic log", "诊断日志") }
    static var settingsAppearance: String { tr("Appearance Settings", "外观设置") }
    static var settingsAppearanceDesc: String { tr("Theme, language, search window", "主题、语言、搜索窗口") }
    static var settingsPasteboard: String { tr("Pasteboard Settings", "剪贴板设置") }
    static var settingsPasteboardDesc: String { tr("Monitoring, sync limits, sounds", "监听、同步限制、提示音") }
    static var settingsStorage: String { tr("Storage Settings", "存储设置") }
    static var settingsStorageDesc: String { tr("Storage path, cleanup", "存储路径、清理") }
    static var settingsNetwork: String { tr("Network Settings", "网络设置") }
    static var settingsNetworkDesc: String { tr("Port, discovery, proxy", "端口、发现、代理") }
    static var settingsShortcut: String { tr("Shortcut Keys", "快捷键") }
    static var settingsShortcutDesc: String { tr("Global shortcuts", "全局快捷键") }
    static var settingsCli: String { tr("Command Line Tool", "命令行工具") }
    static var settingsCliDesc: String { tr("CLI installation", "命令行工具安装") }
    static var theme: String { tr("Theme", "主题") }
    static var language: String { tr("Language", "语言") }
    static var searchWindowHeight: String { tr("Search Window Height", "搜索窗口高度") }
    static var showDockIcon: String { tr("Show Dock Icon", "显示 Dock 图标") }
    static var enableUrlPreview: String { tr("Link Preview", "链接预览") }
    static var enableSoundEffect: String { tr("Sound Effect", "提示音") }
    static var pastePrimaryTypeOnly: String { tr("Paste Primary Type Only", "仅粘贴主类型") }
    static var maxNonFilePasteSize: String { tr("Non-file Size Limit", "非文件大小上限") }
    static var enableSyncText: String { tr("Sync Text", "同步文本") }
    static var enableSyncImage: String { tr("Sync Images", "同步图片") }
    static var enableSyncFile: String { tr("Sync Files", "同步文件") }
    static var useDefaultStoragePath: String { tr("Use Default Storage Path", "使用默认存储路径") }
    static var storagePath: String { tr("Storage Path", "存储路径") }
    static var maxStorage: String { tr("Max Storage", "存储上限") }
    static var enableExpirationCleanup: String { tr("Auto Cleanup", "自动清理") }
    static var cleanupPercentage: String { tr("Cleanup Ratio", "清理比例") }
    static var port: String { tr("Port", "端口") }
    static var portAuto: String { tr("The sync port is managed automatically by the app.", "同步端口由应用自动管理。") }
    static var enableDiscovery: String { tr("Allow Discovery", "允许被发现") }
    static var enableEncryptSync: String { tr("Encrypt Sync", "加密同步") }
    static var blacklist: String { tr("Blacklist", "黑名单") }
    static var useManualProxy: String { tr("Manual Proxy", "手动代理") }
    static var proxyHost: String { tr("Proxy Host", "代理主机") }
    static var proxyPort: String { tr("Proxy Port", "代理端口") }
    static var installed: String { tr("Installed", "已安装") }
    static var notInstalled: String { tr("Not installed", "未安装") }
    static var install: String { tr("Install", "安装") }
    static var uninstall: String { tr("Uninstall", "卸载") }
    static var copyright: String { tr("Copyright", "版权") }
    static var baseInfo: String { tr("Base Info", "基本信息") }
    static var version: String { tr("Version", "版本") }
    static var homeUrl: String { tr("Home", "主页") }
    static var issueTracker: String { tr("Report an Issue", "反馈问题") }
    static var showMain: String { tr("Show Main Window", "显示主窗口") }
    static var showSearch: String { tr("Show/Hide Search Window", "显示/关闭搜索窗口") }
    static var hideWindow: String { tr("Hide Window", "隐藏窗口") }
    static var pasteAction: String { tr("Paste", "粘贴") }
    static var pastePlainText: String { tr("Paste Plain Text", "粘贴纯文本") }
    static var pastePrimaryType: String { tr("Paste Primary Type", "粘贴主类型") }
    static var pasteLocalLast: String { tr("Paste Latest Local Data", "粘贴本地最新数据") }
    static var pasteRemoteLast: String { tr("Paste Latest Remote Data", "粘贴远程最新数据") }
    static var toggleMonitoring: String { tr("Toggle Clipboard Monitoring", "切换剪贴板监听") }
    static var toggleEncrypt: String { tr("Toggle Encryption", "切换加密") }
    static var menuAbout: String { tr("About", "关于") }
    static var menuCheckUpdates: String { tr("Check for Updates", "检查更新") }
    static var menuQuit: String { tr("Quit", "退出") }
    static var menuSearch: String { tr("Search", "搜索") }
    static var alwaysOnTop: String { tr("Always on Top", "置顶显示") }
    static var menuPasteboard: String { tr("Pasteboard", "粘贴板") }
    static var menuPaste: String { tr("Paste", "粘贴") }
    static var shareOrAirDrop: String { tr("Share / AirDrop", "分享 / 隔空投送") }
    static var cliReadyDesc: String { tr("Run mclip in Terminal to copy, paste, or view history", "在终端运行 mclip 即可读写剪贴板或查看历史") }

    static var tagline: String { tr("Cross-device clipboard sync", "跨设备剪贴板同步工具") }

    // Update checker
    static var updateAvailable: String { tr("New Version Available", "发现新版本") }
    static func updateFound(_ current: String, _ latest: String) -> String {
        tr("Current \(current) → Latest \(latest). Open the release page to download?",
           "当前版本 \(current) → 最新版本 \(latest)。是否前往下载页面？")
    }
    static var updateDownload: String { tr("Go to Download", "前往下载") }
    static var updateLatest: String { tr("You are up to date", "已是最新版本") }
    static var updateFailed: String { tr("Update check failed", "检查更新失败") }
    static var updateFailedHint: String { tr("Please check your network connection and try again.", "请检查网络连接后重试。") }
}
