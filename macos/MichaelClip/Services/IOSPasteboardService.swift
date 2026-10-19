import Foundation
import UIKit

// MARK: - Pasteboard service, mirrors com.crosspaste.paste.MacosPasteboardService
// iOS exposes no changeCount before 16.0 and no Carbon hotkey, so this polls
// a hash of the clipboard text instead.

@MainActor
final class IOSPasteboardService: ObservableObject {
    static let shared = IOSPasteboardService()

    @Published var isListening: Bool = false

    private var timer: Timer?
    private var lastHash: String = ""
    private let pollInterval: TimeInterval = 1.0

    private init() {}

    func startListening() {
        guard timer == nil else { return }
        lastHash = currentHash()
        timer = Timer.scheduledTimer(withTimeInterval: pollInterval, repeats: true) { [weak self] _ in
            Task { @MainActor in
                self?.poll()
            }
        }
        isListening = true
    }

    func stopListening() {
        timer?.invalidate()
        timer = nil
        isListening = false
    }

    private func poll() {
        guard isListening else { return }
        let hash = currentHash()
        guard hash != lastHash else { return }
        lastHash = hash
        // Skip a change this app made itself.
        if let pendingIgnore, pendingIgnore == hash {
            pendingIgnore = nil
            return
        }
        if let item = current() {
            capture(item)
        }
    }

    /// Marks the current clipboard as written by this app so the next poll
    /// ignores it. Without this the app captures its own writes, and a paste
    /// received from a peer would show up as a new local copy.
    func ignoreNextChange() {
        pendingIgnore = currentHash()
    }

    private var pendingIgnore: String?

    /// Adds a freshly copied item to the shared store so the list shows it.
    func capture(_ item: PasteItem) {
        let now = Int64(Date().timeIntervalSince1970 * 1000)
        let type: PasteType = item.url != nil ? .url : .text
        let data = PasteData(
            id: now,
            appInstanceId: DeviceIdentity.appInstanceId,
            favorite: false,
            pasteAppearItem: item,
            pasteType: type,
            source: DeviceIdentity.deviceName,
            size: item.size,
            hash: item.hash,
            createTime: now,
            pasteSearchContent: item.text ?? item.url,
            pasteState: 1,
            remote: false
        )
        PasteStore.shared.items.insert(data, at: 0)
    }

    /// A hash of the clipboard text, so copying the same string twice does
    /// not create a duplicate row.
    private func currentHash() -> String {
        guard let text = UIPasteboard.general.string, !text.isEmpty else { return "" }
        return md5(text)
    }

    /// The clipboard as a PasteItem, or nil when it holds no text.
    func current() -> PasteItem? {
        guard let text = UIPasteboard.general.string, !text.isEmpty else { return nil }
        var item = PasteItem(hash: md5(text), size: Int64(text.utf8.count), extraInfo: [:])
        if text.hasPrefix("http://") || text.hasPrefix("https://") {
            item.url = text
        } else {
            item.text = text
        }
        return item
    }
}
