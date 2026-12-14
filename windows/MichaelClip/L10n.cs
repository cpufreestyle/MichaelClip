using MichaelClip.Sync;

namespace MichaelClip;

// MARK: - Localization, mirrors L10n on the Apple side
// Two languages, selected by the user in Settings. Keys mirror the Swift
// table so the Windows build shows the same wording as the other platforms.

public enum Language { English, Chinese }

public static class L10n
{
    private const string Key = "language";
    private static Language current = Language.Chinese;

    // Persisted like the macOS build's UserDefaults entry, so the choice
    // survives a restart instead of silently falling back to Chinese.
    public static Language Current
    {
        get => current;
        set
        {
            current = value;
            SettingsStore.Set(Key, value.ToString());
        }
    }

    /// Reads the persisted language. Call once at startup.
    public static void Load()
    {
        var raw = SettingsStore.GetString(Key);
        if (Enum.TryParse<Language>(raw, true, out var stored))
        {
            current = stored;
        }
    }

    private static string T(string en, string zh) => Current == Language.Chinese ? zh : en;

    public static string AppName => Brand.AppName;
    public static string Tagline => Brand.Tagline;

    // Navigation — wording matches macos/MichaelClip/L10n.swift.
    public static string ClipboardTab => T("Pasteboard", "粘贴板");
    public static string ShowMain => T("Show main window", "显示主窗口");
    public static string ShowMainHint => T("Restore the main window and bring it to the front.",
        "显示主窗口并切到前台。");
    public static string ShowSearch => T("Show search", "显示搜索");
    public static string ShowSearchHint => T("Open the global search window, or close it if already open.",
        "打开全局搜索窗口；已经开着时关闭它。");
    public static string DevicesTab => T("Devices", "设备");
    public static string SettingsTab => T("Settings", "设置");
    public static string ShareTab => T("Share", "分享");
    public static string AboutTab => T("About", "关于");

    // Clipboard screen
    public static string SearchPlaceholder => T("Search Pasteboard", "搜索粘贴板");
    public static string PasteboardListening => T("Clipboard Listening", "剪贴板监听");
    public static string NoPasteboardActivity => T("No pasteboard activity detected yet", "暂无剪贴板活动");
    public static string AllTypes => T("All Types", "全部类型");
    public static string SharePaste => T("Share this item", "分享此条");
    public static string ShareSubtitle => T("Send the clipboard to another device",
        "把剪贴板发送到另一台设备");
    public static string SendCurrent => T("Current clipboard", "当前剪贴板");
    public static string Sending => T("Sending…", "发送中…");
    public static string InviteHint => T("Enter this code on the other device to pair it.",
        "在另一台设备的「设备」页输入这个码即可配对。");
    public static string CopyCode => T("Copy code", "复制配对码");
    public static string NoPairedDeviceHint => T(
        "No paired device yet. Use the code below to pair one first.",
        "还没有配对设备。先用下面的配对码配对一台，之后就能直接把剪贴板发过去。");

    // Network diagnosis
    public static string Diagnose => T("Diagnose", "诊断");
    public static string DiagnoseHint => T("Check why a device is not listed",
        "检查某个地址为什么没出现在设备列表里");
    public static string DiagnosePlaceholder => T("Device IP, e.g. 192.168.1.20",
        "对方 IP，例如 172.16.20.247");
    public static string Diagnosing => T("Probing", "正在探测");
    public static string DiagnoseNeedAddress => T("Enter an IP address first.",
        "请先输入对方的 IP 地址。");

    // Pairing gate for sending
    public static string PairThenSend => T("Pair then send", "配对后发送");
    public static string PairThenSendHint => T(
        "This device has not paired with this one. Pair first, then the clipboard can be sent.",
        "还没有和这台设备配对，配对后才能发送剪贴板。");
    public static string PairRequiredFirst => T(
        "{0} is online but requires pairing. Enter the 6-digit code shown on that device "
        + "in the box below, then send again.",
        "{0} 在线，但要求先配对。请在下方输入框填入对方屏幕上显示的 6 位配对码，配对完成后再发送。");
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
    public static string CopyPaste => T("Copy", "复制");
    public static string DeletePaste => T("Delete", "删除");
    public static string FavoritePaste => T("Favorite", "收藏");
    public static string ClearSearch => T("Clear search", "清除搜索");
    public static string ServerListening => T("Listening", "监听中");
    public static string Online => T("Online", "在线");

    // Devices screen
    public static string LocalPairingCode => T("This device's pairing code", "本机配对码");
    public static string PairingCodeHint => T("6-digit pairing code", "6 位配对码");
    public static string PairingCodeHintLong => T(
        "Type the 6-digit code shown on the other device. It changes every 5 minutes.",
        "输入对方屏幕上显示的 6 位配对码。这个码每 5 分钟自动更换。");
    public static string PairingCodeExpired => T(
        "That code has expired — the other device rotates it every 5 minutes. "
        + "Read the current code from its screen and try again.",
        "这个配对码已经过期（对方每 5 分钟换一次）。请看一眼对方屏幕上的新码，重新输入。");
    public static string PairingCodeRejected => T(
        "The other device rejected the code. Check the digits and try again.",
        "对方拒绝了这个配对码。核对一下数字再试。");
    public static string PairingUnreachable => T(
        "Could not reach the other device. Check it is awake and on the same network.",
        "连不上对方。确认那台设备醒着、并且在同一个网络里。");
    public static string PairingOk => T("Paired with {0}.", "已与 {0} 配对。");

    // Search filters
    public static string FilterAllTime => T("All time", "全部时间");
    public static string FilterToday => T("Today", "今天");
    public static string FilterLast7Days => T("Last 7 days", "近 7 天");
    public static string FilterLast30Days => T("Last 30 days", "近 30 天");
    public static string AllSources => T("All sources", "全部来源");
    public static string LocalSource => T("This device", "本机");
    public static string SearchNoResult => T("No match", "没有匹配");
    public static string SearchCount => T("{0} results", "{0} 条");
    public static string PairWithDevice => T("Pair a device", "配对设备");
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
    public static string PortUnreachable => T("service unreachable · tap to diagnose",
        "未找到同步服务 · 点此诊断");
    public static string RetryResolve => T("Retry", "重试连接");
    public static string PortNotReady => T("Peer's sync port is not ready yet. Wait for discovery to finish and try again.", "对方同步端口尚未解析完成，请稍候重试。");
    public static string Forget => T("Forget", "忘记此设备");

    // Settings sections
    public static string Appearance => T("Appearance", "外观");
    public static string PasteboardSection => T("Pasteboard", "粘贴板");
    public static string StorageSection => T("Storage", "存储");
    public static string NetworkSection => T("Network", "网络");
    public static string ShortcutSection => T("Shortcut Keys", "快捷键");
    public static string CliSection => T("CLI Tool", "命令行工具");

    // Appearance
    public static string Theme => T("Theme", "主题");
    public static string ThemeSystem => T("System", "跟随系统");
    public static string ThemeLight => T("Light", "浅色");
    public static string ThemeDark => T("Dark", "深色");
    public static string LanguageSetting => T("Language", "语言");
    public static string SearchWindowHeight => T("Search window height", "搜索窗口高度");
    public static string EnableUrlPreview => T("URL preview", "URL 预览");
    public static string TipEnableUrlPreview => T(
        "Fetch the page title when you copy a link so it is easier to recognize later (needs internet).",
        "复制网址时抓取网页标题，让记录更容易认出来（需要联网）。");

    // Startup
    public static string LaunchAtStartup => T("Launch at startup", "开机启动");
    public static string TipLaunchAtStartup => T(
        "Start MichaelClip automatically when you sign in to Windows, so clipboard sync is ready right away.",
        "登录 Windows 时自动启动 MichaelClip，让剪贴板同步一开机就就绪。");

    // Pasteboard
    public static string PastePrimaryTypeOnly => T("Primary type only", "仅粘贴主类型");
    public static string TipPastePrimaryTypeOnly => T(
        "When one item carries both text and an image, paste only its primary type so you do not get a duplicate.",
        "一条记录同时有文字和图片时，只按主要类型粘贴，避免贴出重复内容。");
    public static string MaxNonFilePasteSize => T("Max non-file paste size", "最大非文件粘贴大小");
    public static string TipMaxNonFilePasteSize => T(
        "Text and images larger than this are not kept in history. Files are not affected.",
        "超过这个大小的文字和图片不再存入记录，文件不受限制。");
    public static string Sound => T("Sound", "声音");
    public static string SyncText => T("Sync text", "同步文本");
    public static string TipSyncText => T(
        "Sync copied text to paired devices. Turn it off to keep text on this device only.",
        "把复制的文字同步给已配对的设备；关掉后文字只留在本机。");

    // Storage
    public static string StoragePath => T("Storage path", "存储路径");
    public static string MaxStorage => T("Max storage", "最大存储");
    public static string TipMaxStorage => T(
        "Disk cap for history. Once reached, older records are removed according to the cleanup settings.",
        "历史记录占用磁盘的上限，达到后按清理设置删掉旧记录。");
    public static string ExpireCleanup => T("Expire cleanup", "过期清理");
    public static string TipExpireCleanup => T(
        "Automatically remove the oldest records when storage reaches its limit.",
        "存储用量达到上限时，自动删除最旧的记录。");
    public static string CleanupPercent => T("Cleanup percent", "清理百分比");
    public static string TipCleanupPercent => T(
        "How much of the oldest history to remove in one cleanup. Higher values free more space at once.",
        "每次清理删掉最旧记录的百分比。数值越大，一次释放的空间越多。");

    // Network
    public static string SyncPort => T("Sync port", "同步端口");
    public static string TipSyncPort => T(
        "Port the sync service listens on. If it is busy the app falls back to a spare port; this shows the one in use.",
        "同步服务监听的端口。被占用时会自动换到备用端口，这里显示当前实际使用的端口。");
    public static string Discovery => T("Discovery", "局域网发现");
    public static string TipDiscovery => T(
        "Find peers on the same network via mDNS and broadcast. Turn it off to stop automatic discovery.",
        "通过 mDNS 和局域网广播寻找同一网络里的其他设备。关掉后设备列表不再自动更新。");
    public static string SubnetScan => T("Scan subnet for peers", "扫描子网查找设备");
    public static string TipSubnetScan => T(
        "Actively probe this subnet for peers that do not announce themselves. Faster than waiting, but briefly creates more network traffic.",
        "主动扫描本网段，找出没有广播自己的设备。比等待发现快，但会短暂产生较多网络请求。");
    public static string EncryptedSync => T("Encrypted sync", "加密同步");
    public static string TipEncryptedSync => T(
        "Encrypt clipboard transfers between paired devices. Both devices must use the same setting.",
        "配对设备之间加密传输剪贴板内容。两端设置要一致，否则无法同步。");
    public static string Blacklist => T("Blacklist", "黑名单");
    public static string TipBlacklist => T(
        "IPs you do not want to receive clipboard from, separated by commas.",
        "不想接收其剪贴板的设备 IP，用逗号分隔。");
    public static string ManualProxy => T("Manual proxy", "手动代理");
    public static string TipManualProxy => T(
        "Reach peers through a proxy, useful across subnets or remote links.",
        "通过代理连接对端设备，适合跨网段或远程场景。");
    public static string ProxyHost => T("Proxy host", "代理主机");
    public static string ProxyPort => T("Proxy port", "代理端口");

    // CLI
    public static string InstallCli => T("Install CLI", "安装命令行工具");
    public static string UninstallCli => T("Uninstall CLI", "卸载命令行工具");

    // Support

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

    // Plain-language explanations shown when hovering a shortcut name.
    public static string TipActionPaste => T(
        "Write the selected record to the clipboard, then press Ctrl+V in the target app.",
        "把选中的记录写入剪贴板，然后到目标程序里按 Ctrl+V。");
    public static string TipActionPastePlainText => T(
        "Paste the selected record as plain text, dropping links and rich formatting.",
        "把选中的记录当作纯文本粘贴，去掉链接和富文本格式。");
    public static string TipActionPastePrimaryType => T(
        "Paste only the item's primary type: an image record pastes the image, not its caption.",
        "只粘贴这条记录的主要类型：图片记录就贴图片，而不是附带的文字。");
    public static string TipActionPasteLocalLast => T(
        "Write this device's most recent copy to the clipboard without opening the window.",
        "把本机最近一次复制的内容直接写入剪贴板，不用打开窗口挑。");
    public static string TipActionPasteRemoteLast => T(
        "Write the most recent item synced from another device to the clipboard.",
        "把其他设备最近同步过来的内容直接写入剪贴板。");
    public static string TipActionHideWindow => T(
        "Minimize the main window; clipboard listening keeps running.",
        "把主窗口最小化到后台，剪贴板监听继续工作。");
    public static string TipActionToggleMonitoring => T(
        "Turn clipboard monitoring on or off. When off, new copies are not recorded.",
        "一键开关剪贴板监听。关掉后不再记录新复制的内容。");
    public static string TipActionToggleEncrypt => T(
        "Turn sync encryption on or off. Both devices must use the same setting.",
        "一键开关同步加密。两端设置要一致。");

    // Shortcut settings
    public static string ShortcutKeys => T("Shortcut Keys", "快捷键");
    public static string ShortcutKeysDesc => T("Global shortcuts", "全局快捷键");
    public static string ShortcutNotSet => T("Not set", "未设置");
    public static string ShortcutRecording => T("Press the new shortcut…", "按下新快捷键…");
    public static string ShortcutChange => T("Change", "更改");
    public static string ShortcutResetDefault => T("Reset to default", "恢复默认");
    public static string ShortcutResetAll => T("Reset all", "全部恢复默认");
    public static string ShortcutHookError => T(
        "The global shortcut listener could not start. Some security software blocks keyboard hooks.",
        "全局快捷键监听启动失败。部分安全软件会拦截键盘钩子。");
    public static string ShortcutClear => T("Clear", "清除");
    public static string ShortcutModifierRequired => T(
        "Include at least one of Ctrl, Alt, Shift or Command",
        "至少包含 Ctrl、Alt、Shift 或 Command 之一");

    // About / updates
    public static string AboutText => T(
        $"{Brand.AppName} {Brand.Version} ({Brand.Revision})\n{Brand.Copyright}",
        $"{Brand.AppName} {Brand.Version} ({Brand.Revision})\n{Brand.Copyright}");
    public static string Quit => T("Quit", "退出");
    public static string CheckUpdates => T("Check for updates", "检查更新");
    public static string UpdateNotChecked => T("Not checked yet", "尚未检查更新");
    public static string UpdateChecking => T("Checking…", "正在检查…");
    public static string UpdateUpToDate => T("You're up to date", "已是最新版本");
    public static string UpdateAvailable => T("New version available", "发现新版本");
    public static string UpdateDownload => T("Download", "前往下载");
    public static string UpdateCheckFailed => T(
        "Could not check (offline?). Open the releases page to see if there is a newer build.",
        "检查失败（可能离线）。可打开发布页查看是否有新版本。");
    public static string UpdateBalloonTitle => T("Update available", "发现新版本");
    public static string UpdateBalloonText => T(
        "New version {0} is available. Open About to download.",
        "新版本 {0} 已发布，打开「关于」页下载。");
}
