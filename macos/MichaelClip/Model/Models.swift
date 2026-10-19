import SwiftUI

// MARK: - Paste data model, mirrors com.crosspaste.paste.PasteData / PasteItem / PasteType

enum PasteType: Int, CaseIterable, Codable {
    case invalid = -1
    case text = 0
    case url = 1
    case html = 2
    case file = 3
    case image = 4
    case rtf = 5
    case color = 6

    var name: String {
        switch self {
        case .invalid: return "invalid"
        case .text: return "text"
        case .url: return "link"
        case .html: return "html"
        case .file: return "file"
        case .image: return "image"
        case .rtf: return "rtf"
        case .color: return "color"
        }
    }

    var priority: Int {
        switch self {
        case .invalid: return -1
        case .text: return 0
        case .url: return 1
        case .image: return 2
        case .rtf: return 3
        case .html: return 4
        case .color: return 5
        case .file: return 6
        }
    }

    var displayName: String {
        switch self {
        case .text: return L10n.typeText
        case .url: return L10n.typeUrl
        case .html: return L10n.typeHtml
        case .file: return L10n.typeFile
        case .image: return L10n.typeImage
        case .rtf: return L10n.typeRtf
        case .color: return L10n.typeColor
        case .invalid: return ""
        }
    }

    var icon: String {
        switch self {
        case .text: return "textformat"
        case .url: return "link"
        case .html: return "chevron.left.forwardslash.chevron.right"
        case .file: return "doc"
        case .image: return "photo"
        case .rtf: return "doc.richtext"
        case .color: return "paintpalette"
        case .invalid: return "questionmark"
        }
    }
}

struct PasteItem: Identifiable, Codable {
    var id: String { hash }
    let hash: String
    let size: Int64
    let extraInfo: [String: String]

    // Text
    var text: String?
    // Url
    var url: String?
    // Html
    var html: String?
    // Color
    var color: String?
    // Rtf
    var rtf: String?
    // Image / File, mirrors ImagesPasteItem / FilesPasteItem
    var relativePathList: [String]?
    var count: Int?
    var fileInfoTreeMap: [String: FileInfoTree]?
    /// MIME type identifiers, e.g. "image/x-java-image" on the JVM side.
    var identifiers: String?
    /// Directory under the user data root that holds the bytes.
    var basePath: String?

    init(hash: String,
         size: Int64,
         extraInfo: [String: String],
         text: String? = nil,
         url: String? = nil,
         html: String? = nil,
         color: String? = nil,
         rtf: String? = nil,
         relativePathList: [String]? = nil,
         count: Int? = nil,
         fileInfoTreeMap: [String: FileInfoTree]? = nil,
         identifiers: String? = nil,
         basePath: String? = nil) {
        self.hash = hash
        self.size = size
        self.extraInfo = extraInfo
        self.text = text
        self.url = url
        self.html = html
        self.color = color
        self.rtf = rtf
        self.relativePathList = relativePathList
        self.count = count
        self.fileInfoTreeMap = fileInfoTreeMap
        self.identifiers = identifiers
        self.basePath = basePath
    }

    var isImage: Bool { relativePathList != nil && !relativePathList!.isEmpty }

    /// Local file URL for the first image, when it exists on disk.
    var firstFileURL: URL? {
        guard let rel = relativePathList?.first, let base = basePath else { return nil }
        return AppPaths.userData.appendingPathComponent(base).appendingPathComponent(rel)
    }
}

struct FileInfoTree: Identifiable, Codable {
    var id: String { name }
    let name: String
    let type: String
    let size: Int64
    let hash: String
}

struct PasteData: Identifiable, Codable {
    let id: Int64
    let appInstanceId: String
    var favorite: Bool
    let pasteAppearItem: PasteItem
    let pasteType: PasteType
    let source: String
    let size: Int64
    let hash: String
    let createTime: Int64
    let pasteSearchContent: String?
    var pasteState: Int
    var remote: Bool

    var type: PasteType { pasteType }

    var isFileType: Bool { pasteType == .file || pasteType == .image }

    var typeName: String { pasteType.name }

    var date: Date { Date(timeIntervalSince1970: Double(createTime) / 1000) }
}

// MARK: - AppConfig, mirrors com.crosspaste.config.DesktopAppConfig

struct AppConfig: Codable {
    var language: String = ""
    var font: String = ""
    var enableAutoStartUp: Bool = true
    var enableDebugMode: Bool = false
    var isFollowSystemTheme: Bool = true
    var isDarkTheme: Bool = false
    var searchWindowHeight: Int = 332
    var showDockIcon: Bool = true
    var port: Int = 13129
    var enableEncryptSync: Bool = true
    var enableExpirationCleanup: Bool = true
    var imageCleanTimeIndex: Int = 6
    var fileCleanTimeIndex: Int = 6
    var enableThresholdCleanup: Bool = true
    var maxStorage: Int64 = 2048
    var cleanupPercentage: Int = 20
    var enableDiscovery: Bool = true
    var blacklist: String = "[]"
    var enableSkipPreLaunchPasteboardContent: Bool = true
    var lastPasteboardChangeCount: Int = 0
    var enablePasteboardListening: Bool = true
    var sourceExclusions: String = "[]"
    var showTutorial: Bool = true
    var maxBackupFileSize: Int64 = 32
    var enabledSyncFileSizeLimit: Bool = true
    var maxSyncFileSize: Int64 = 512
    var maxNonFilePasteSize: Int64 = 8
    var useDefaultStoragePath: Bool = true
    var storagePath: String = ""
    var enableSoundEffect: Bool = true
    var enableUrlPreview: Bool = true
    var legacySoftwareCompatibility: Bool = false
    var pastePrimaryTypeOnly: Bool = true
    var useNetworkInterfaces: String = "[]"
    var ocrLanguage: String = ""
    var useManualProxy: Bool = false
    var proxyType: String = "HTTP"
    var proxyHost: String = "127.0.0.1"
    var proxyPort: String = "7890"
    var showGrantAccessibility: Bool = false
    var showInstallCliPrompt: Bool = true
    var enableClipboardRelay: Bool = true
    var enableSyncText: Bool = true
    var enableSyncUrl: Bool = true
    var enableSyncHtml: Bool = true
    var enableSyncRtf: Bool = true
    var enableSyncImage: Bool = true
    var enableSyncFile: Bool = true
    var enableSyncColor: Bool = true
    var enableRemoteShowPairingCode: Bool = true
    var enableMcpServer: Bool = true
    var mcpServerPort: Int = 0
    var networkBlockingDismissedFingerprint: String = ""
    var lastSeenChangelogVersion: String = ""
}

