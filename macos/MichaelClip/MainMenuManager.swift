import SwiftUI
import AppKit

// MARK: - Native menu bar, mirrors com.crosspaste.ui.DesktopMenuBarKt

@MainActor
final class MainMenuManager {
    static let shared = MainMenuManager()

    func build() {
        let main = NSMenu()

        let appItem = NSMenuItem()
        appItem.submenu = NSMenu()
        let appMenu = appItem.submenu!
        appMenu.addItem(withTitle: L10n.menuAbout, action: #selector(showAbout), keyEquivalent: "")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: L10n.menuCheckUpdates, action: #selector(checkUpdates), keyEquivalent: "")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: L10n.menuQuit, action: #selector(quit), keyEquivalent: "q")
        for item in appMenu.items { item.target = self }

        let windowItem = NSMenuItem()
        windowItem.submenu = NSMenu()
        let windowMenu = windowItem.submenu!
        windowMenu.addItem(withTitle: L10n.showMain, action: #selector(showMain), keyEquivalent: "s")
        windowMenu.addItem(withTitle: L10n.showSearch, action: #selector(showSearch), keyEquivalent: "o")
        windowMenu.addItem(withTitle: L10n.hideWindow, action: #selector(hideWindow), keyEquivalent: "w")
        windowMenu.addItem(.separator())
        windowMenu.addItem(withTitle: L10n.alwaysOnTop, action: #selector(toggleAlwaysOnTop), keyEquivalent: "")
        for item in windowMenu.items {
            item.target = self
            if item.keyEquivalentModifierMask.isEmpty {
                item.keyEquivalentModifierMask = [.option, .command]
            }
        }

        let pasteItem = NSMenuItem()
        pasteItem.submenu = NSMenu()
        let pasteMenu = pasteItem.submenu!
        pasteMenu.addItem(withTitle: L10n.pasteAction, action: #selector(pasteSelected), keyEquivalent: "/")
        pasteMenu.addItem(withTitle: L10n.pastePlainText, action: #selector(pastePlainText), keyEquivalent: "")
        pasteMenu.addItem(withTitle: L10n.pastePrimaryType, action: #selector(pastePrimaryType), keyEquivalent: "")
        pasteMenu.addItem(withTitle: L10n.pasteLocalLast, action: #selector(pasteLocalLast), keyEquivalent: "")
        pasteMenu.addItem(withTitle: L10n.pasteRemoteLast, action: #selector(pasteRemoteLast), keyEquivalent: "")
        for item in pasteMenu.items {
            item.target = self
            if item.keyEquivalentModifierMask.isEmpty {
                item.keyEquivalentModifierMask = [.option, .command]
            }
        }

        let boardItem = NSMenuItem()
        boardItem.submenu = NSMenu()
        let boardMenu = boardItem.submenu!
        boardMenu.addItem(withTitle: L10n.toggleMonitoring, action: #selector(togglePasteboard), keyEquivalent: "")
        boardMenu.addItem(withTitle: L10n.toggleEncrypt, action: #selector(toggleEncrypt), keyEquivalent: "")
        for item in boardMenu.items { item.target = self }

        main.addItem(appItem)
        main.addItem(windowItem)
        main.addItem(pasteItem)
        main.addItem(boardItem)
        NSApp.mainMenu = main
    }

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

