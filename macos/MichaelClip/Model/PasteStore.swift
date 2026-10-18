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

    @Published var items: [PasteData] = []
    @Published var selectedType: PasteType?

    private init() {
        reload()
    }

    func reload() {
        items = SampleData.shared.items
        if let selectedType {
            items = items.filter { $0.type == selectedType }
        }
    }

    func toggleFavorite(_ item: PasteData) {
        guard let idx = items.firstIndex(where: { $0.id == item.id }) else { return }
        items[idx].favorite.toggle()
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

