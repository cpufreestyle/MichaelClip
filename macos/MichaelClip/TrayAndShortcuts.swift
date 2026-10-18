import SwiftUI
import AppKit

// MARK: - Tray, mirrors com.crosspaste.ui.tray.TrayViewKt

@MainActor
final class TrayManager: NSObject {
    static let shared = TrayManager()

    private var statusItem: NSStatusItem?

    func setup() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        rebuild()
    }

    func rebuild() {
        guard let statusItem else { return }
        let menu = NSMenu()

        menu.addItem(withTitle: L10n.showMain, action: #selector(showMain), keyEquivalent: "")
        menu.addItem(withTitle: L10n.showSearch, action: #selector(showSearch), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: L10n.toggleMonitoring, action: #selector(togglePasteboard), keyEquivalent: "")
        menu.addItem(withTitle: L10n.toggleEncrypt, action: #selector(toggleEncrypt), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: L10n.menuQuit, action: #selector(quit), keyEquivalent: "q")

        for item in menu.items { item.target = self }

        statusItem.menu = menu
        statusItem.button?.image = NSImage(systemSymbolName: "paperclip", accessibilityDescription: Brand.name)
        statusItem.button?.image?.isTemplate = true
    }

    @MainActor @objc func showMain() { WindowOpener.show("main") }
    @MainActor @objc func showSearch() { WindowOpener.show("search") }
    @MainActor @objc func togglePasteboard() { PasteboardService.shared.isListening.toggle() }
    @MainActor @objc func toggleEncrypt() { ConfigStore.shared.config.enableEncryptSync.toggle() }
    @MainActor @objc func quit() { NSApp.terminate(nil) }
}

// MARK: - Global shortcuts, mirrors com.crosspaste.listener.DesktopGlobalListener
// shortcut_keys/Macos.properties: show_main=42+3675+51, show_search=42+3675+57,
// paste=3675+47 (42=Shift, 3675=Option+Command).

final class ShortcutListener {
    static let shared = ShortcutListener()

    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?

    func start() {
        let mask = (1 << CGEventType.keyDown.rawValue)
        guard let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: CGEventMask(mask),
            callback: { _, type, event, _ in
                if type == .keyDown {
                    ShortcutListener.shared.handle(event)
                }
                return Unmanaged.passRetained(event)
            },
            userInfo: nil
        ) else { return }
        eventTap = tap
        runLoopSource = CFMachPortCreateRunLoopSource(nil, tap, 0)
        CFRunLoopAddSource(CFRunLoopGetCurrent(), runLoopSource, .commonModes)
    }

    private func handle(_ event: CGEvent) {
        let flags = event.flags
        guard flags.contains([.maskAlternate, .maskCommand]) else { return }
        let keyCode = event.getIntegerValueField(.keyboardEventKeycode)

        DispatchQueue.main.async {
            switch keyCode {
            case 1:  // S -> show main window
                WindowOpener.show("main")
            case 31: // O -> show search window
                WindowOpener.show("search")
            case 44: // / -> paste selected
                SearchWindowModel.shared.pasteSelected()
            default:
                break
            }
        }
    }
}

