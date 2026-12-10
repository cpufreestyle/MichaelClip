import SwiftUI
import AppKit

// MARK: - Menu actions, mirrors com.crosspaste.ui.DesktopMenuBarKt
// The menu items themselves are declared with SwiftUI `.commands` on the App's
// Settings scene (see MichaelClipApp.swift). This class only provides the
// targets those buttons call. A previous attempt here set NSApp.mainMenu
// imperatively; SwiftUI re-imposed its own default menu right after
// applicationDidFinishLaunching because the app has a Settings scene, so the
// custom items never appeared. Declarative `.commands` is the supported path.

@MainActor
final class MainMenuManager {
    static let shared = MainMenuManager()

    @MainActor @objc func showAbout() {
        MainWindowModel.shared.select(.about)
        WindowOpener.show("main")
    }

    @MainActor @objc func checkUpdates() {
        Task { @MainActor in
            let info = await UpdateChecker.check()
            let alert = NSAlert()
            alert.alertStyle = .informational
            alert.addButton(withTitle: "OK")
            if info.available {
                alert.messageText = L10n.updateAvailable
                alert.informativeText = "\(L10n.updateFound(Brand.version, info.version))"
                alert.addButton(withTitle: L10n.updateDownload)
                let response = alert.runModal()
                if response == .alertSecondButtonReturn,
                   let url = URL(string: info.releaseUrl) {
                    NSWorkspace.shared.open(url)
                }
            } else if info.checked {
                alert.messageText = L10n.updateLatest
                alert.informativeText = Brand.versionString
                alert.runModal()
            } else {
                alert.messageText = L10n.updateFailed
                alert.informativeText = L10n.updateFailedHint
                alert.runModal()
            }
        }
    }
    @MainActor @objc func quit() { NSApp.terminate(nil) }
    @MainActor @objc func showMain() { WindowOpener.show("main") }
    @MainActor @objc func showSearch() { WindowOpener.show("search") }

    @MainActor @objc func hideWindow() {
        for window in NSApp.windows where window.isVisible {
            window.orderOut(nil)
        }
    }

    @MainActor @objc func toggleAlwaysOnTop() {
        for window in NSApp.windows {
            window.level = window.level == .floating ? .normal : .floating
        }
    }

    @MainActor @objc func pasteSelected() { SearchWindowModel.shared.pasteSelected() }
    @MainActor @objc func pastePlainText() { SearchWindowModel.shared.pasteSelected() }
    @MainActor @objc func pastePrimaryType() { SearchWindowModel.shared.pasteSelected() }
    @MainActor @objc func pasteLocalLast() {}
    @MainActor @objc func pasteRemoteLast() {}
    @MainActor @objc func togglePasteboard() { PasteboardService.shared.isListening.toggle() }
    @MainActor @objc func toggleEncrypt() { ConfigStore.shared.config.enableEncryptSync.toggle() }
}

