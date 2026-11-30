import Foundation
import CryptoKit

// MD5, matching the Kotlin side which hashes the stored JSON payload
func md5(_ string: String) -> String {
    let digest = Insecure.MD5.hash(data: Data(string.utf8))
    return digest.map { String(format: "%02x", $0) }.joined()
}

// MARK: - Shared paste store, mirrors com.crosspaste.paste.PasteDao.searchPasteDataFlow
// In the full replica this is backed by SQLite; here it holds the same
// PasteDataEntity rows the desktop app writes, so both targets show identical data.

@MainActor
final class PasteStore: ObservableObject {
    static let shared = PasteStore()

    @Published private(set) var items: [PasteData] = []
    @Published var selectedType: PasteType? {
        didSet {
            applyFilter()
        }
    }

    private var allItems: [PasteData] = []
    private static let maxItems = 500

    /// Where captured and received pastes live between launches.
    private static let storeFile: URL = {
        AppPaths.userData.appendingPathComponent("pastes.json")
    }()

    private init() {
        reload()
    }

    func reload() {
        allItems = load() ?? SampleData.shared.items
        applyFilter()
    }

    private func applyFilter() {
        if let selectedType {
            items = allItems.filter { $0.type == selectedType }
        } else {
            items = allItems
        }
    }

    /// Adds a captured or received paste at the top and persists the list.
    func add(_ item: PasteData) {
        // If the exact same item already exists within the list, remove the
        // older duplicate so it moves cleanly to the front. If it is already
        // the top item within 2 seconds (e.g. capture + relay echo), drop it.
        if let existingIdx = allItems.firstIndex(where: { $0.hash == item.hash }) {
            if existingIdx == 0 && abs(allItems[0].createTime - item.createTime) < 2000 {
                return
            }
            allItems.remove(at: existingIdx)
        }
        allItems.insert(item, at: 0)
        while allItems.count > Self.maxItems {
            allItems.removeLast()
        }
        applyFilter()
        save()
    }

    /// Drops every stored paste and the file backing it.
    func clear() {
        allItems.removeAll()
        items.removeAll()
        try? FileManager.default.removeItem(at: Self.storeFile)
    }

    private func save() {
        AppPaths.ensureAllExist()
        let itemsToSave = allItems
        DispatchQueue.global(qos: .utility).async {
            let encoder = JSONEncoder()
            guard let data = try? encoder.encode(itemsToSave) else { return }
            try? data.write(to: Self.storeFile, options: .atomic)
        }
    }

    private func load() -> [PasteData]? {
        guard let data = try? Data(contentsOf: Self.storeFile),
              let decoded = try? JSONDecoder().decode([PasteData].self, from: data)
        else { return nil }
        return decoded
    }

    func toggleFavorite(_ item: PasteData) {
        guard let idx = allItems.firstIndex(where: { $0.id == item.id }) else { return }
        allItems[idx].favorite.toggle()
        applyFilter()
        save()
    }
}

// MARK: - SyncRuntimeInfoEntity, mirrors com.crosspaste.db.sync.SyncRuntimeInfoEntity

struct SyncDevice: Identifiable {
    var id: String { appInstanceId }
    let appInstanceId: String
    let appVersion: String
    let userName: String
    let deviceId: String
    let deviceName: String
    let platformName: String
    let platformArch: String
    let platformBitMode: Int
    let platformVersion: String
    let hostInfo: String
    let port: Int
    let noteName: String?
    let connectState: Int
    let allowSend: Bool
    let allowReceive: Bool
}

// MARK: - Sample data matching the real database layout (PasteDataEntity rows)

final class SampleData {
    static let shared = SampleData()

    let items: [PasteData]

    private init() {
        items = [
            PasteData(id: 487, appInstanceId: "533F774E-1839-5C4F-B3CB-972E81A8006F", favorite: false,
                      pasteAppearItem: PasteItem(hash: md5("a"), size: 118, extraInfo: [:],
                                                 text: "MichaelClip 让剪贴板在 Mac、iPhone 与 Android 之间自动同步"),
                      pasteType: .text, source: "MichaelClip", size: 118, hash: md5("a"),
                      createTime: 1791985448272, pasteSearchContent: "MichaelClip 剪贴板同步", pasteState: 1, remote: false),
            PasteData(id: 484, appInstanceId: "392b8ab413f4ea44", favorite: false,
                      pasteAppearItem: PasteItem(hash: md5("b"), size: 96, extraInfo: [:],
                                                 url: "https://example.com/getting-started"),
                      pasteType: .url, source: "", size: 96, hash: md5("b"),
                      createTime: 1791984577186, pasteSearchContent: "https://example.com/getting-started", pasteState: 1, remote: true),
            PasteData(id: 482, appInstanceId: "533F774E-1839-5C4F-B3CB-972E81A8006F", favorite: true,
                      pasteAppearItem: PasteItem(hash: md5("c"), size: 154, extraInfo: [:],
                                                 html: "<h1>Hello MichaelClip</h1><p>复制一次，处处可用。</p>"),
                      pasteType: .html, source: "MichaelClip", size: 154, hash: md5("c"),
                      createTime: 1791886092388, pasteSearchContent: "Hello MichaelClip", pasteState: 1, remote: false),
        ]
    }
}

