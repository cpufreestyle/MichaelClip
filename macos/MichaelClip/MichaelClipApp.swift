import SwiftUI
import AppKit
import Combine

// MARK: - App entry, mirrors com.crosspaste.CrossPaste.main + DesktopAppWindowManager
// Windows are created with AppKit directly so the exact size and position from
// DesktopAppSize.createAppSizeValue are honoured (SwiftUI's Window scene
// applies its own autosave frame and ignores defaultSize when a frame exists).

@main
struct MichaelClipApp: App {
    // 不能是 private 且未使用的：NSApplicationDelegateAdaptor 依赖这个属性
    // 持有 delegate 对象。命名成 _appDelegate 的存储形式可确保引用存活，
    // 否则 delegate 可能被释放，applicationShouldHandleReopen 等回调永不触发
    // —— 表现就是双击桌面图标完全没反应。
    @NSApplicationDelegateAdaptor(AppDelegate.self) var appDelegate

    var body: some Scene {
        // Both windows are opened programmatically by WindowManager, so the
        // scene body is empty. Settings is a single scene-less app.
        Settings {
            EmptyView()
        }
        .commands {
            // App menu: insert after About.
            CommandGroup(after: .appInfo) {
                Button(action: { MainMenuManager.shared.checkUpdates() }) { Text(L10n.menuCheckUpdates) }
            }
            // Window menu additions (showMain / showSearch / hideWindow /
            // alwaysOnTop). Insert after the built-in window arrangement.
            CommandGroup(after: .windowArrangement) {
                Divider()
                Button(action: { MainMenuManager.shared.showMain() }) { Text(L10n.showMain) }
                    .keyboardShortcut("s", modifiers: [.command, .option])
                Button(action: { MainMenuManager.shared.showSearch() }) { Text(L10n.showSearch) }
                    .keyboardShortcut("o", modifiers: [.command, .option])
                Button(action: { MainMenuManager.shared.hideWindow() }) { Text(L10n.hideWindow) }
                    .keyboardShortcut("w", modifiers: [.command, .option])
                Button(action: { MainMenuManager.shared.toggleAlwaysOnTop() }) { Text(L10n.alwaysOnTop) }
            }
            // Paste actions — new top-level menu.
            CommandMenu(Text(L10n.menuPaste)) {
                Button(action: { MainMenuManager.shared.pasteSelected() }) { Text(L10n.pasteAction) }
                    .keyboardShortcut("/", modifiers: [.command, .option])
                Button(action: { MainMenuManager.shared.pastePlainText() }) { Text(L10n.pastePlainText) }
                Button(action: { MainMenuManager.shared.pastePrimaryType() }) { Text(L10n.pastePrimaryType) }
                Button(action: { MainMenuManager.shared.pasteLocalLast() }) { Text(L10n.pasteLocalLast) }
                Button(action: { MainMenuManager.shared.pasteRemoteLast() }) { Text(L10n.pasteRemoteLast) }
            }
            // Clipboard monitoring / encryption toggles — new top-level menu.
            CommandMenu(Text(L10n.menuPasteboard)) {
                Button(action: { MainMenuManager.shared.togglePasteboard() }) { Text(L10n.toggleMonitoring) }
                Button(action: { MainMenuManager.shared.toggleEncrypt() }) { Text(L10n.toggleEncrypt) }
            }
        }
    }
}

// MARK: - AppDelegate + window management, mirrors DesktopAppWindowManager

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var cancellables = Set<AnyCancellable>()
    /// Static handle so views can reach the window manager without casting
    /// NSApp.delegate, which is a nonisolated property.
    static var shared: AppDelegate?

    override init() {
        super.init()
        // 显式挂到 NSApp.delegate：仅依赖 @NSApplicationDelegateAdaptor 时，
        // applicationDidBecomeActive / applicationShouldHandleReopen 等回调在
        // 部分环境下不会送达 —— 表现就是点 Dock 图标 App 激活了但窗口不出来。
        NSApp.delegate = self
    }

    private var mainWindow: NSWindow?
    private var searchWindow: NSWindow?
    /// Width to restore when leaving Settings.
    private var settingsReturnWidth: CGFloat?

    /// Settings needs ~1000pt for its sidebar plus detail controls; the list
    /// screens are comfortable at 700pt.
    private let settingsWindowWidth: CGFloat = 1000

    func applyWindowWidth(for screen: MainWindowModel.Screen) {
        guard let w = mainWindow else { return }
        let target: CGFloat = screen == .settings ? settingsWindowWidth : Layout.mainWindowSize.width
        guard abs(w.frame.width - target) > 1 else { return }

        if screen == .settings && settingsReturnWidth == nil {
            settingsReturnWidth = w.frame.width
        }

        // Defer to the next turn of the main run loop: a SwiftUI Window scene
        // re-imposes the hosting view's ideal size right after setFrame, so an
        // immediate resize gets clobbered.
        DispatchQueue.main.async {
            var frame = w.frame
            let delta = target - frame.width
            frame.size.width = target
            // Keep the top-left corner anchored (AppKit origins are bottom-left).
            frame.origin.x -= delta
            w.setFrame(frame, display: true, animate: true)
        }
    }
    func applicationDidFinishLaunching(_ notification: Notification) {
        AppDelegate.shared = self
        applyActivationPolicy()

        // Window first: if any of the services below throws, the user still
        // gets a visible window instead of a silent no-op app.
        showMain()

        AppPaths.ensureAllExist()
        TrayManager.shared.setup()
        ShortcutListener.shared.start()
        PasteboardService.shared.start()
        // The trust records have to survive a restart, otherwise a peer that
        // lost its token cannot recover on its own.
        PairingCode.shared.restoreTrusted()
        // Captured pastes belong in the same store the UI reads from, and the
        // store persists them. Without this the collector's own array is the
        // only place a copied item ever lands.
        PasteboardService.shared.onChange = { data in
            PasteStore.shared.add(data)
            // Auto-sync: a fresh local copy goes to every paired device.
            PasteRelay.shared.forward(data, originId: DeviceIdentity.appInstanceId)
        }
        DiagLog.write("APP", "launch version=\(Brand.version) device=\(DeviceIdentity.deviceName) instance=\(DeviceIdentity.appInstanceId)")
        startSync()
        startSyncHealthCheck()
        startWindowRestorePolling()
    }

    // MARK: Sync health watchdog

    private var syncHealthTimer: Timer?
    private var syncHealthFailures = 0

    /// The OS does not report a wedged listener as `.failed`: the socket stays
    /// in LISTEN, accepts TCP, then resets when the request arrives. That is
    /// what a long-running instance eventually degenerates into here, and the
    /// visible effect is "other machines stop finding this one" — mDNS still
    /// advertises, but every `/sync/syncInfo` probe is dropped.
    ///
    /// A loopback request every 12s catches this state. Two consecutive
    /// failures restart the listener, which is cheap and restores discovery.
    private func startSyncHealthCheck() {
        syncHealthTimer?.invalidate()
        syncHealthTimer = Timer.scheduledTimer(withTimeInterval: 12, repeats: true) { [weak self] _ in
            Task { @MainActor in await self?.checkSyncHealth() }
        }
    }

    /// `URLSession` uses a shared cache and connection pool; a fresh session
    /// per probe guarantees the request actually reaches the listener instead
    /// of a cached response.
    private nonisolated static let healthSession: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 3
        config.timeoutIntervalForResource = 4
        config.requestCachePolicy = .reloadIgnoringLocalCacheData
        return URLSession(configuration: config)
    }()

    private func checkSyncHealth() async {
        let currentPort = SyncServer.shared.port
        guard currentPort != 0 else { return }

        var request = URLRequest(
            url: URL(string: "http://127.0.0.1:\(currentPort)/sync/syncInfo")!
        )
        request.timeoutInterval = 3
        request.cachePolicy = .reloadIgnoringLocalCacheData

        var healthy = false
        do {
            let (_, response) = try await Self.healthSession.data(for: request)
            if let http = response as? HTTPURLResponse, http.statusCode == 200 {
                healthy = true
            }
        } catch {
            healthy = false
        }

        if healthy {
            syncHealthFailures = 0
            return
        }

        syncHealthFailures += 1
        NSLog("MichaelClip: sync health check failed (\(syncHealthFailures)/2)")
        DiagLog.write("HEALTH", "probe 127.0.0.1:\(currentPort) failed (\(syncHealthFailures)/2)")
        if syncHealthFailures >= 2 {
            syncHealthFailures = 0
            NSLog("MichaelClip: restarting unresponsive sync listener")
            DiagLog.write("HEALTH", "restarting listener (preferred=\(ConfigStore.shared.config.port))")
            SyncServer.shared.restart(preferredPort: ConfigStore.shared.config.port)
        }
    }

    /// 窗口恢复的可靠机制。
    /// 实测证明：在 SwiftUI + Settings scene + 沙箱 组合下，
    /// applicationDidBecomeActive 与 NSWorkspace.didActivateApplicationNotification 都不能依赖。
    /// 改用轮该：每 0.8s 检查「自身是否为前台 App 且主窗口不可见」，满足则拉起窗口。
    /// 这样点 Dock 图标 / cmd+tab 切回都能把窗口带回来。
    private func startWindowRestorePolling() {
        Timer.scheduledTimer(withTimeInterval: 0.8, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                let isFront = NSWorkspace.shared.frontmostApplication?.bundleIdentifier == "com.michaelqiu.clip"
                // isMiniaturized 必须单独排除：窗口被收进 Dock 后 isVisible 同样是
                // false，只看 isVisible 会把它当成「窗口丢了」，每 0.8s 拉回来一次
                // —— 表现就是点黄色按钮最小化后立刻弹回，按钮等于失效。
                guard let w = self.mainWindow, !w.isVisible, !w.isMiniaturized else { return }
                if isFront { self.showMain() }
            }
        }
    }

    /// 让设置里的「显示 Dock 图标」真正生效。
    /// 之前 Info.plist 写死 LSUIElement=YES（accessory 策略），这个开关读了却没人用，
    /// 用户既没有 Dock 图标可点，菜单栏 App 又会在最后一个窗口 orderOut 后终止 ——
    /// 表现就是「双击桌面图标打不开」。现在按配置切换激活策略。
    func applyActivationPolicy() {
        let showDock = ConfigStore.shared.config.showDockIcon
        NSApp.setActivationPolicy(showDock ? .regular : .accessory)
    }

    /// LSUIElement = agent app（无 Dock 图标）。App 已在运行时双击桌面图标，
    /// macOS 发的是 reopen 事件而不是 launch；不实现这个方法，双击就毫无反应，
    /// 用户看到的就是「点图标打不开」。
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        NSLog("MichaelClip: applicationShouldHandleReopen flag=(flag)")
        // 统一走 showMain：它能处理「窗口被 orderOut 隐藏」的情况，
        // 直接 makeKeyAndOrderFront 对已隐藏的窗口无效。
        showMain()
        applyActivationPolicy()
        NSApp.activate(ignoringOtherApps: true)
        return true
    }

    /// 点 Dock 图标（或 cmd+tab 切回）时 macOS 发的是 activate，不是 reopen。
    /// 只实现 applicationShouldHandleReopen 时，关掉窗口后再点 Dock 图标
    /// App 只会被激活而窗口永远不会出来 —— 表现就是「打不开」。
    func applicationDidBecomeActive(_ notification: Notification) {
        // 防级层：若此回调在某环境下能送达，也不会拖丢窗口恢复。
        // 最小化本身不触发这个回调（已实测），所以在这里还原最小化的窗口
        // 是安全的：只有用户主动把 App 切回前台（点 Dock 图标、cmd+tab）
        // 才会走到这里，正是期望的行为。
        if let w = mainWindow, !w.isVisible {
            showMain()
        }
    }

    // MARK: Sync, mirrors CrossPaste.startApplication

    /// Keeps mDNS advertising in lockstep with the listener's real state.
    /// The listener resolves its port asynchronously, and it differs from the
    /// configured one when the preferred port was busy. More importantly, a
    /// stopped or failed listener previously left its last port published:
    /// `port == 0` returned early and `.failed` kept the stale port, so the UI
    /// showed "Stopped" + "mDNS: advertising" while LAN peers kept dialing a
    /// dead port. Advertising must stop the moment the listener is not ready.
    private func observeServerPort() {
        Publishers.CombineLatest(SyncServer.shared.$isRunning, SyncServer.shared.$port)
            .removeDuplicates { $0.0 == $1.0 && $0.1 == $1.1 }
            .sink { [self] running, port in
                Task { @MainActor in
                    if running && port != 0 {
                        DiagLog.write("MDNS", "startAdvertising port=\(port)")
                        BonjourService.shared.startAdvertising(port: port)
                    } else {
                        DiagLog.write("MDNS", "stopAdvertising isRunning=\(running) port=\(port)")
                        BonjourService.shared.stopAdvertising()
                    }
                }
            }
            .store(in: &cancellables)
        // Published values only emit on change, so an already-resolved state
        // before subscribing never arrives. Sync it now.
        applyAdvertisingState()
    }

    private func applyAdvertisingState() {
        if SyncServer.shared.isRunning && SyncServer.shared.port != 0 {
            BonjourService.shared.startAdvertising(port: SyncServer.shared.port)
        } else {
            BonjourService.shared.stopAdvertising()
        }
    }

    private func startSync() {
        DiagLog.write("SYNC", "startSync preferredPort=\(ConfigStore.shared.config.port)")
        // Subscribe before starting so the first port change is not missed.
        observeServerPort()
        // The preferred port is the configured sync port; when it is taken
        // (the real CrossPaste app owns 13129 on this machine) fall back to an
        // ephemeral port so this instance can still serve and advertise.
        do {
            try SyncServer.shared.start(preferredPort: ConfigStore.shared.config.port)
        } catch {
            do {
                try SyncServer.shared.start(preferredPort: 0)
            } catch {
                NSLog("MichaelClip: sync start failed: " + error.localizedDescription)
                DiagLog.write("SYNC", "start FAILED \(error.localizedDescription)")
                return
            }
        }

        BonjourService.shared.startBrowsing()
        // UDP fallback for peers whose mDNS daemon is unavailable (HyperOS).
        BroadcastDiscovery.shared.start()
        PairingService.shared.start()
    }

    // MARK: Frame centring, mirrors DesktopAppSize.getMainWindowState (WindowPosition.Center)

    /// 窗口是否完整落在某块屏幕内；不在就移回主屏中央。
    /// 多屏环境下最小化再还原，窗口会停在 deminiaturize 前的坐标，
    /// 而那个坐标可能在副屏或屏外，用户回到主屏就「找不到窗口」。
    private static func ensureOnScreen(_ window: NSWindow) {
        let frame = window.frame
        let onSomeScreen = NSScreen.screens.contains { screen in
            screen.frame.intersects(frame) &&
            screen.frame.insetBy(dx: -frame.width / 2, dy: -frame.height / 2).contains(frame.origin)
        }
        guard !onSomeScreen else { return }
        let primary = NSScreen.screens.min {
            abs($0.frame.origin.x) + abs($0.frame.origin.y) <
                abs($1.frame.origin.x) + abs($1.frame.origin.y)
        } ?? NSScreen.screens[0]
        let visible = primary.visibleFrame
        window.setFrameOrigin(NSPoint(
            x: visible.origin.x + (visible.width - frame.width) / 2,
            y: visible.origin.y + (visible.height - frame.height) / 2
        ))
    }

    private func centerFrame(_ size: NSSize) -> NSRect {
        // Pick the screen that owns the menu bar (origin closest to 0,0),
        // which is the one the user considers primary.
        let screen = NSScreen.screens.min {
            abs($0.frame.origin.x) + abs($0.frame.origin.y) <
                abs($1.frame.origin.x) + abs($1.frame.origin.y)
        } ?? NSScreen.screens[0]
        let visible = screen.visibleFrame
        let x = visible.origin.x + (visible.width - size.width) / 2
        let y = visible.origin.y + (visible.height - size.height) / 2
        return NSRect(x: x.rounded(), y: y.rounded(), width: size.width, height: size.height)
    }

    // MARK: Main window, DesktopAppSize.mainWindowSize = 700 x 600

    func showMain() {
        // 只要窗口对象存在就复用它：被 orderOut 隐藏后 isVisible 为 false，
        // 若按 isVisible 判断就会走到下面的创建分支，造出第二个窗口而旧窗口仍然
        // 隐藏着 —— 用户看到的就是「双击图标打不开」。
        if let mainWindow, mainWindow.contentView != nil {
            // 从 Dock 图标 / 重新打开进来时，最小化状态要一起还原；
            // makeKeyAndOrderFront 对收进 Dock 的窗口只会把它排到前面，不会展开。
            if mainWindow.isMiniaturized {
                mainWindow.deminiaturize(nil)
            }
            mainWindow.makeKeyAndOrderFront(nil)
            mainWindow.orderFrontRegardless()
            // 最小化/隐藏期间窗口可能停在副屏或屏外（多屏环境下 deminiaturize
            // 不重新定位）。检查是否落在任一屏幕内，不在就移回主屏中央。
            Self.ensureOnScreen(mainWindow)
            NSApp.activate(ignoringOtherApps: true)
            return
        }
        let size = NSSize(width: Layout.mainWindowSize.width, height: Layout.mainWindowSize.height)
        let window = NSWindow(
            contentRect: NSRect(origin: .zero, size: size),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = Brand.name
        window.titleVisibility = .visible
        window.titlebarAppearsTransparent = false
        window.isMovableByWindowBackground = false
        // The window stays opaque. Making it translucent also makes AppKit
        // draw the titlebar transparent, and the title then disappears over
        // whatever happens to be behind the window. Glass is confined to the
        // views instead, where it samples the app's own surfaces.
        window.backgroundColor = NSColor(Color.menuBackground(ThemeStore.shared.isDark ? .dark : .light))
        window.contentView = NSHostingView(rootView: MainWindowContent())
        window.setFrame(centerFrame(size), display: false)
        window.minSize = NSSize(width: Layout.mainWindowSize.width, height: CGFloat(Layout.minSearchWindowHeight))
        // maxSize 必须大于主屏可见区域：全屏（fullScreenPrimary）时窗口要长到整屏，
        // 上限设得比屏幕小会把全屏效果吃掉。用屏幕 frame 动态取，避免写死数值在多屏上失效。
        let primary = NSScreen.screens.min {
            abs($0.frame.origin.x) + abs($0.frame.origin.y) <
                abs($1.frame.origin.x) + abs($1.frame.origin.y)
        } ?? NSScreen.screens[0]
        window.maxSize = NSSize(width: primary.frame.width, height: primary.frame.height)
        // macOS 只有把窗口标成 fullScreenPrimary，绿按钮才会变成「全屏」而不是「zoom」。
        // 没有它时 AXFullScreenButton 不存在，用户找不到放大/全屏入口。
        window.collectionBehavior = [.fullScreenPrimary]
        // 关闭窗口时不要释放它：默认 isReleasedWhenClosed=true，关闭即 dealloc，
        // 而 mainWindow 仍持有这个指针。下次 reopen -> showMain() 触达野指针，
        // 在 objc_retain 上 SIGSEGV（表现为「双击图标打不开」且进程秒退）。
        window.isReleasedWhenClosed = false
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        mainWindow = window
        NSLog("showMain: mainWindow assigned, frame=\(window.frame)")
    }

    // MARK: Search window, height from AppConfig.searchWindowHeight

    func showSearch() {
        if let searchWindow, searchWindow.isVisible {
            searchWindow.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            return
        }

        let width: CGFloat = 640
        let height = CGFloat(SearchWindowModel.shared.height)
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: width, height: height),
            styleMask: [.titled, .closable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = "Search"
        window.titleVisibility = .visible
        window.titlebarAppearsTransparent = false
        window.isMovableByWindowBackground = false
        window.backgroundColor = NSColor(Color.searchBackground(ThemeStore.shared.isDark ? .dark : .light))
        window.contentView = NSHostingView(rootView: SearchWindowContent())
        window.setFrame(centerFrame(NSSize(width: width, height: height)), display: false)
        window.minSize = NSSize(width: width, height: CGFloat(Layout.minSearchWindowHeight))
        window.maxSize = NSSize(width: width, height: CGFloat(Layout.maxSearchWindowHeight))
        // 同上：关闭不释放，避免 searchWindow 变野指针
        window.isReleasedWhenClosed = false
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        searchWindow = window
    }

    func hideWindows() {
        mainWindow?.orderOut(nil)
        searchWindow?.orderOut(nil)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false
    }
}

// MARK: - Window opener used by menus, tray and shortcuts

@MainActor
enum WindowOpener {
    static func show(_ id: String) {
        guard let delegate = NSApp.delegate as? AppDelegate else { return }
        switch id {
        case "main": delegate.showMain()
        case "search": delegate.showSearch()
        default: break
        }
    }
}

