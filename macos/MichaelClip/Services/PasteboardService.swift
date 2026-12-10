import SwiftUI
import AppKit
import Carbon.HIToolbox

// MARK: - Pasteboard service, mirrors com.crosspaste.paste.MacosPasteboardService
// Change-count polling matches MacosPasteboardService.currentChangeCount

@MainActor
final class PasteboardService: ObservableObject {
    static let shared = PasteboardService()

    @Published var isListening: Bool = true
    @Published var lastChangeCount: Int = 0

    private let pasteboard = NSPasteboard.general
    private var timer: Timer?
    private var collected: [PasteData] = []

    var onChange: ((PasteData) -> Void)?

    func start() {
        lastChangeCount = pasteboard.changeCount
        // A copy that is overwritten before the next tick cannot be recovered at
        // all, so the interval is the only thing standing between two quick
        // successive copies and the first one vanishing. 0.35s lost them; 0.12s
        // reads a paste made a fifth of a second after another one.
        timer = Timer.scheduledTimer(withTimeInterval: 0.12, repeats: true) { [weak self] _ in
            Task { @MainActor in
                self?.poll()
            }
        }
    }

    func stop() {
        timer?.invalidate()
        timer = nil
    }

    private func poll() {
        guard isListening else { return }
        guard pasteboard.changeCount != lastChangeCount else { return }
        NSLog("poll: changeCount \(pasteboard.changeCount), types=\(pasteboard.types?.map { $0.rawValue } ?? [])")
        // Read the contents first and commit the change count afterwards.
        //
        // The old order took the count, advanced lastChangeCount to it, and only
        // then read the pasteboard. When the pasteboard changed between those two
        // steps the item that triggered the change was never seen, and the value
        // read late was recorded instead; because lastChangeCount described the
        // superseded change, the next tick treated the same value as unseen and
        // recorded it again. So a copy made while anything else touched the
        // clipboard was dropped and its successor appeared twice - "I copied A,
        // the other device shows B".
        //
        // Committing the count after the read means the recorded content and the
        // committed count describe the same state, and a change that lands during
        // the read is picked up on the next tick instead of being lost.
        guard let item = PasteItem.from(pasteboard: pasteboard) else {
            lastChangeCount = pasteboard.changeCount
            return
        }
        lastChangeCount = pasteboard.changeCount
        collect(item)
    }

    /// Writes an item to the system clipboard and suppresses re-collecting it.
    func writeToClipboard(_ item: PasteItem) {
        item.write(to: pasteboard)
        lastChangeCount = pasteboard.changeCount
        NSLog("writeToClipboard: wrote to system clipboard, updated changeCount to \(lastChangeCount)")
    }

    /// Mirrors PasteCollector: builds a PasteData from the item just read from
    /// the system clipboard. The item is passed in rather than re-read so the
    /// recorded content is exactly the one the change was detected for.
    func collect(_ item: PasteItem) {
        let data = PasteData(
            id: Int64(Date().timeIntervalSince1970 * 1000),
            appInstanceId: DeviceIdentity.appInstanceId,
            favorite: false,
            pasteAppearItem: item,
            pasteType: item.pasteType,
            source: frontmostAppBundleId(),
            size: item.size,
            hash: item.hash,
            createTime: Int64(Date().timeIntervalSince1970 * 1000),
            pasteSearchContent: item.searchContent,
            pasteState: 1,
            remote: false
        )
        collected.insert(data, at: 0)
        if collected.count > 500 { collected.removeLast() }
        onChange?(data)
    }

    func write(_ data: PasteData) {
        pasteboard.clearContents()
        data.pasteAppearItem.write(to: pasteboard)
        lastChangeCount = pasteboard.changeCount
    }

    private func frontmostAppBundleId() -> String {
        NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? ""
    }
}

// MARK: - PasteItem <-> NSPasteboard bridging

extension PasteItem {
    var pasteType: PasteType {
        if url != nil { return .url }
        if html != nil { return .html }
        if relativePathList != nil {
            // ImagesPasteItem and FilesPasteItem share the file-list shape;
            // the identifier is what tells them apart.
            if let ids = identifiers, ids.hasPrefix("image") { return .image }
            return .file
        }
        if color != nil { return .color }
        if rtf != nil { return .rtf }
        if text != nil { return .text }
        return .invalid
    }

    var searchContent: String {
        if isImage {
            // Images have no text; index the file name so search still works.
            return relativePathList?.joined(separator: " ") ?? "image"
        }
        return [text, url, html, color].compactMap { $0 }.joined(separator: " ")
    }

    /// Directory that holds image bytes for one paste, mirrors
    /// DesktopAppPathProvider.resolve(..., .imageFileType).
    static let imageDirName = "images"

    static func from(pasteboard: NSPasteboard) -> PasteItem? {
        // Priority: image, URL, plain text, then the wrapper formats (html,
        // rtf, file). A copy usually carries several flavours at once, and
        // the first flavour that matches wins.
        //
        // Images come before text: a screenshot on the clipboard also carries
        // a file promise, and the image is what the user expects to sync.
        //
        // Plain text comes before HTML on purpose. Chat and mail clients put
        // the readable message on the string flavour and a serialized wrapper
        // (`<head><meta charset=…></head><pre style=…>`) on the HTML one, so
        // preferring HTML turned an ordinary copy into an unreadable blob.
        // HTML is only used when there is no plain-text alternative at all.
        if let img = Self.readImage(from: pasteboard) {
            if let item = persist(img) {
                return item
            }
        }
        if let s = pasteboard.string(forType: .URL), let u = URL(string: s) {
            return PasteItem(hash: PasteItem.hash(of: s), size: Int64(s.utf8.count),
                             extraInfo: [:], url: u.absoluteString)
        }
        if let s = pasteboard.string(forType: .string) {
            let trimmed = s.trimmingCharacters(in: .whitespacesAndNewlines)
            if let color = Self.parseColor(trimmed) {
                return PasteItem(hash: PasteItem.hash(of: color), size: Int64(s.utf8.count),
                                 extraInfo: [:], color: color)
            }
            if !trimmed.isEmpty {
                return PasteItem(hash: PasteItem.hash(of: s), size: Int64(s.utf8.count),
                                 extraInfo: [:], text: s)
            }
        }
        if let htmlData = pasteboard.data(forType: .html), let s = String(data: htmlData, encoding: .utf8) {
            return PasteItem(hash: PasteItem.hash(of: s), size: Int64(s.utf8.count),
                             extraInfo: [:], html: s)
        }
        if let rtf = pasteboard.data(forType: .rtfd) ?? pasteboard.data(forType: .rtf) {
            return PasteItem(hash: PasteItem.hash(of: rtf.base64EncodedString()), size: Int64(rtf.count),
                             extraInfo: [:], rtf: rtf.base64EncodedString())
        }
        if let s = pasteboard.string(forType: .string) {
            return PasteItem(hash: PasteItem.hash(of: s), size: Int64(s.utf8.count),
                             extraInfo: [:], text: s)
        }
        return nil
    }

    func write(to pasteboard: NSPasteboard) {
        pasteboard.clearContents()
        if let fileURL = firstFileURL, let img = NSImage(contentsOf: fileURL) {
            pasteboard.writeObjects([img])
            return
        }
        if let url, let u = URL(string: url) {
            pasteboard.writeObjects([u as NSURL])
            return
        }
        if let html {
            pasteboard.setData(Data(html.utf8), forType: .html)
            return
        }
        if let rtf, let data = Data(base64Encoded: rtf) {
            pasteboard.setData(data, forType: .rtf)
            return
        }
        if let text {
            pasteboard.setString(text, forType: .string)
            return
        }
    }

    /// Reads a bitmap off the pasteboard. NSImage(pasteboard:) misses some
    /// payloads (a bare TIFF, for instance), so try the concrete types first.
    static func readImage(from pasteboard: NSPasteboard) -> NSImage? {
        let types: [NSPasteboard.PasteboardType] = [.png, .tiff]
        for type in types {
            if let data = pasteboard.data(forType: type), let img = NSImage(data: data) {
                return img
            }
        }
        return NSImage(pasteboard: pasteboard)
    }

    /// Writes an NSImage to PNG under the app's image directory and returns the
    /// matching PasteItem. Mirrors ImagesPasteItem's JSON shape.
    static func persist(_ image: NSImage) -> PasteItem? {
        NSLog("persist: got image \(image.size)")
        guard let tiff = image.tiffRepresentation,
              let rep = NSBitmapImageRep(data: tiff),
              let png = rep.representation(using: .png, properties: [:]) else {
            NSLog("persist: conversion failed, tiff=\(image.tiffRepresentation?.count ?? -1)")
            return nil
        }

        let instance = DeviceIdentity.appInstanceId
        let day = Self.dayStamp()
        let id = Int64(Date().timeIntervalSince1970 * 1000)
        let fileName = UUID().uuidString.uppercased() + ".png"
        let relative = instance + "/" + day + "/" + String(id) + "/" + fileName

        let dir = AppPaths.images
            .appendingPathComponent(instance)
            .appendingPathComponent(day)
            .appendingPathComponent(String(id), isDirectory: true)
        NSLog("persist: dir=\(dir.path) png=\(png.count)B")
        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            try png.write(to: dir.appendingPathComponent(fileName))
        } catch {
            NSLog("persist: write failed \(error)")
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
            basePath: Self.imageDirName
        )
    }

    private static func dayStamp() -> String {
        let f = DateFormatter()
        f.dateFormat = "yyyy-MM-dd"
        return f.string(from: Date())
    }

    static func hash(of s: String) -> String {
        // MD5, matching CrossPaste's hash algorithm on the stored JSON payload
        return md5(s)
    }

    static func parseColor(_ s: String) -> String? {
        let pattern = "^#([A-Fa-f0-9]{6}|[A-Fa-f0-9]{3})$"
        return s.range(of: pattern, options: .regularExpression) != nil ? s : nil
    }
}


// MARK: - MD5 (matches the Kotlin side which hashes the stored JSON)


