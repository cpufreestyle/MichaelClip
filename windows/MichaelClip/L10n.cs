namespace MichaelClip;

// MARK: - Localization, mirrors L10n on the Apple side
// Two languages, selected by the user in Settings. Keys mirror the Swift
// table so the Windows build shows the same wording as the other platforms.

public enum Language { English, Chinese }

public static class L10n
{
    public static Language Current { get; set; } = Language.Chinese;

    private static string T(string en, string zh) => Current == Language.Chinese ? zh : en;

    public static string AppName => Brand.AppName;
    public static string Tagline => Brand.Tagline;

    // Navigation — wording matches macos/MichaelClip/L10n.swift.
    public static string ClipboardTab => T("Pasteboard", "粘贴板");
    public static string ShowMain => T("Show main window", "显示主窗口");
    public static string ShowSearch => T("Show search", "显示搜索");
    public static string DevicesTab => T("Devices", "设备");
    public static string SettingsTab => T("Settings", "设置");
    public static string ShareTab => T("Share", "分享");
    public static string AboutTab => T("About", "关于");

    // Clipboard screen
    public static string SearchPlaceholder => T("Search Pasteboard", "搜索粘贴板");
    public static string PasteboardListening => T("Clipboard Listening", "剪贴板监听");
    public static string NoPasteboardActivity => T("No pasteboard activity detected yet", "暂无剪贴板活动");
    public static string AllTypes => T("All Types", "全部类型");
    public static string TypeText => T("Text", "文本");
    public static string TypeUrl => T("Link", "链接");
    public static string TypeHtml => T("Web", "网页");
    public static string TypeFile => T("File", "文件");
    public static string TypeImage => T("Image", "图片");
    public static string TypeRtf => T("Rich text", "富文本");
    public static string TypeColor => T("Color", "颜色");
    public static string EmptyClipboard => T("Nothing copied yet", "还没有复制过内容");
    public static string Copy => T("Copy", "复制");
    public static string Copied => T("Copied", "已复制");
    public static string ClearAll => T("Clear all", "清空");

    // Devices screen
    public static string LocalPairingCode => T("This device's pairing code", "本机配对码");
    public static string PairingCodeHint => T("6-digit pairing code", "6 位配对码");
    public static string Pair => T("Pair", "配对");
    public static string RotateCode => T("New code", "换一个");
    public static string SendClipboard => T("Send clipboard", "发送剪贴板");
    public static string PairedDevices => T("Paired devices", "已配对设备");
    public static string Browsing => T("Browsing", "正在发现");
    public static string FoundCount(int n) => T($"Found {n}", $"发现 {n} 台");
    public static string NoDevices => T("No devices found", "未发现设备");
    public static string NoDevicesHint => T(
        "Device discovery needs local network access. Allow it in Windows settings, " +
        "and devices running MichaelClip on the same network will appear here.",
        "设备发现需要本地网络权限。请在系统设置中允许本地网络访问，" +
        "随后同一网络内运行 MichaelClip 的设备会自动出现在这里。");
    public static string Paired => T("Paired", "已配对");
    public static string NothingToSend => T("Nothing to send", "没有可发送的内容");
    public static string Sent => T("Sent", "已发送");
    public static string SendFailed => T("Send failed", "发送失败");
    public static string SelectDeviceFirst => T("Select a device first", "请先选择设备");
    public static string ResolvingPort => T("resolving port…", "正在解析端口…");
    public static string PortNotReady => T("Peer's sync port is not ready yet. Wait for discovery to finish and try again.", "对方同步端口尚未解析完成，请稍候重试。");
    public static string Forget => T("Forget", "忘记此设备");

    // Settings
    public static string Appearance => T("Appearance", "外观");
    public static string Theme => T("Theme", "主题");
    public static string ThemeSystem => T("System", "跟随系统");
    public static string ThemeLight => T("Light", "浅色");
    public static string ThemeDark => T("Dark", "深色");
    public static string LanguageSetting => T("Language", "语言");
    public static string Sync => T("Sync", "同步");
    public static string EnableRelay => T("Write received items to clipboard", "收到内容自动写入剪贴板");
    public static string EnableCapture => T("Watch the clipboard", "监听剪贴板");
    public static string SyncPort => T("Sync port", "同步端口");
    public static string Version => T("Version", "版本");


    // Shortcut actions (mirror com.crosspaste.listener.DesktopShortcutKeys)
    public static string ActionPaste => T("Paste", "粘贴");
    public static string ActionPastePlainText => T("Paste as plain text", "粘贴为纯文本");
    public static string ActionPastePrimaryType => T("Paste primary type", "粘贴主类型");
    public static string ActionPasteLocalLast => T("Paste local last", "粘贴本机最近");
    public static string ActionPasteRemoteLast => T("Paste remote last", "粘贴对端最近");
    public static string ActionHideWindow => T("Hide window", "隐藏窗口");
    public static string ActionToggleMonitoring => T("Toggle monitoring", "开关监听");
    public static string ActionToggleEncrypt => T("Toggle encryption", "开关加密");

    // Shortcut settings
    public static string ShortcutKeys => T("Shortcut Keys", "快捷键");
    public static string ShortcutKeysDesc => T("Global shortcuts", "全局快捷键");
    public static string ShortcutNotSet => T("Not set", "未设置");
    public static string ShortcutRecording => T("Press the new shortcut…", "按下新快捷键…");
    public static string ShortcutResetDefault => T("Reset to default", "恢复默认");
    public static string ShortcutResetAll => T("Reset all", "全部恢复默认");
    public static string ShortcutHookError => T(
        "The global shortcut listener could not start. Some security software blocks keyboard hooks.",
        "全局快捷键监听启动失败。部分安全软件会拦截键盘钩子。");
    public static string ShortcutClear => T("Clear", "清除");
    public static string ShortcutModifierRequired => T(
        "Include at least one of Ctrl, Alt, Shift or Command",
        "至少包含 Ctrl、Alt、Shift 或 Command 之一");

    // About
    public static string AboutText => T(
        $"{Brand.AppName} {Brand.Version} ({Brand.Revision})\n{Brand.Copyright}",
        $"{Brand.AppName} {Brand.Version} ({Brand.Revision})\n{Brand.Copyright}");
}
