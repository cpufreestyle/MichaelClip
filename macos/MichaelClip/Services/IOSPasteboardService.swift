import Foundation

// watchOS exposes no pasteboard API at all, so the whole read path is
// compiled out there and the service stays a no-op.
#if canImport(UIKit)
import UIKit
#endif

// MARK: - Pasteboard service, mirrors com.crosspaste.paste.MacosPasteboardService
// iOS has no changeCount and no pasteboard-changed notification for copies
// made by other apps. Polling is the usual workaround, but every read of
// UIPasteboard.general raises the system "pasted from" banner, so a timer
// makes that banner flicker. This checks on the moments the user expects
// instead: when the app comes to the foreground, and on demand.

@MainActor
final class IOSPasteboardService: ObservableObject {
    static let shared = IOSPasteboardService()

    @Published var isListening: Bool = false

    private var lastHash: String = ""
    private var pendingIgnore: String?

    private init() {}

    /// Records the current clipboard as seen, without capturing it.
    /// Idempotent, so re-entering the foreground never re-arms the service.
    func startListening() {
        lastHash = currentHash()
        isListening = true
    }

    func stopListening() {
        isListening = false
    }

    /// Whether a check would be allowed right now. Listening follows the
    /// user's switch, so a disabled clipboard stays unread even when the
    /// user asks for a refresh.
    var isEnabled: Bool {
        ConfigStore.shared.config.enablePasteboardListening
    }

    /// Re-arms after the user turns listening back on. Without this the
    /// switch had no effect: `startListening` only ever runs once, from the
    /// `.task` at launch, so toggling it off left a stale hash behind.
    func setEnabled(_ enabled: Bool) {
        ConfigStore.shared.update(\.enablePasteboardListening, enabled)
        if enabled {
            startListening()
        } else {
            stopListening()
        }
    }

    /// Captures whatever is on the clipboard now. Called when the app
    /// becomes active and when the user asks for a refresh.
    func checkNow() {
        guard isListening else { return }
        let hash = currentHash()
        guard hash != lastHash else { return }
        lastHash = hash
        if let pending = pendingIgnore, pending == hash {
            self.pendingIgnore = nil
            return
        }
        if let item = current() {
            capture(item)
        }
    }

    /// Marks the current clipboard as written by this app so the next check
    /// ignores it. Without this the app captures its own writes, and a
    /// paste received from a peer would show up as a new local copy.
    func ignoreNextChange() {
        pendingIgnore = currentHash()
    }

    private func capture(_ item: PasteItem) {
        let now = Int64(Date().timeIntervalSince1970 * 1000)
        let type: PasteType
        if item.isImage {
            type = .image
        } else if item.url != nil {
            type = .url
        } else {
            type = .text
        }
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
            pasteSearchContent: item.isImage ? "image" : (item.text ?? item.url),
            pasteState: 1,
            remote: false
        )
        PasteStore.shared.add(data)
        // Auto-sync: a fresh local copy goes to every paired device.
        PasteRelay.shared.forward(data, originId: DeviceIdentity.appInstanceId)
        #if os(iOS)
        // A physical watch is only reachable through this phone.
        WatchRelay.shared.send(data)
        #endif
    }

    /// A hash of the clipboard content (image or text), so copying the same item twice does
    /// not create a duplicate row.
    private func currentHash() -> String {
        #if canImport(UIKit) && !os(watchOS)
        let pb = UIPasteboard.general
        if pb.hasImages, let img = pb.image, let png = img.pngData() {
            return md5(png.base64EncodedString())
        }
        guard let text = pb.string, !text.isEmpty else { return "" }
        return md5(text)
        #else
        return ""
        #endif
    }

    /// The clipboard as a PasteItem, or nil when it holds no supported content.
    func current() -> PasteItem? {
        #if canImport(UIKit) && !os(watchOS)
        let pb = UIPasteboard.general
        if pb.hasImages, let img = pb.image, let item = persistImage(img) {
            return item
        }
        guard let text = pb.string, !text.isEmpty else { return nil }
        var item = PasteItem(hash: md5(text), size: Int64(text.utf8.count), extraInfo: [:])
        if text.hasPrefix("http://") || text.hasPrefix("https://") {
            item.url = text
        } else {
            item.text = text
        }
        return item
        #else
        return nil
        #endif
    }

    #if canImport(UIKit) && !os(watchOS)
    private func persistImage(_ image: UIImage) -> PasteItem? {
        guard let png = image.pngData() else { return nil }
        let instance = DeviceIdentity.appInstanceId
        let f = DateFormatter()
        f.dateFormat = "yyyy-MM-dd"
        let day = f.string(from: Date())
        let id = Int64(Date().timeIntervalSince1970 * 1000)
        let fileName = UUID().uuidString.uppercased() + ".png"
        let relative = instance + "/" + day + "/" + String(id) + "/" + fileName

        let dir = AppPaths.images
            .appendingPathComponent(instance)
            .appendingPathComponent(day)
            .appendingPathComponent(String(id), isDirectory: true)

        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            try png.write(to: dir.appendingPathComponent(fileName))
        } catch {
            return nil
        }

        let fileHash = md5(png.base64EncodedString())
        return PasteItem(
            hash: md5(relative),
            size: Int64(png.count),
            extraInfo: [:],
            relativePathList: [relative],
            count: 1,
            fileInfoTreeMap: [fileName: FileInfoTree(
                name: fileName,
                type: "file",
                size: Int64(png.count),
                hash: fileHash
            )],
            identifiers: "image/x-java-image",
            basePath: "images"
        )
    }
    #endif
}
