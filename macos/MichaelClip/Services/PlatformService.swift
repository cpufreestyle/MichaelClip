import Foundation
#if os(watchOS)
import WatchKit
#endif
#if canImport(UIKit)
import UIKit
#endif

// MARK: - Platform descriptor, mirrors com.crosspaste.platform.Platform
// Shared between the macOS and iOS targets (DesktopPlatformUtils.getPlatform()).

struct PlatformInfo {
    let name: String
    let arch: String
    let bitMode: Int
    let version: String

    #if os(macOS)
    static let current = PlatformInfo(
        name: "Macos",
        arch: "aarch64",
        bitMode: 64,
        version: ProcessInfo.processInfo.operatingSystemVersionString
    )
    #elseif os(watchOS)
    // watchOS reports the same UIDevice family as iOS, so the branch below
    // would name it "iPhone". Keep the wire value distinct so peers can tell
    // a watch apart from a phone.
    static let current = PlatformInfo(
        name: "Watch",
        arch: "aarch64",
        bitMode: 64,
        version: WKInterfaceDevice.current().systemVersion
    )
    #else
    static let current = PlatformInfo(
        name: "iPhone",
        arch: "aarch64",
        bitMode: 64,
        version: UIDevice.current.systemVersion
    )
    #endif

    var isMacos: Bool { name == "Macos" }
    var isIphone: Bool { name == "iPhone" }
    var isIpad: Bool { name == "iPad" }

    static let windows = "Windows"
    static let macos = "Macos"
    static let linux = "Linux"
    static let iphone = "iPhone"
    static let ipad = "iPad"
    static let android = "Android"
    static let harmony = "Harmony"
    static let watch = "Watch"
    static let chromeExtension = "Chrome Extension"
    static let unknownOS = "Unknown"
}

// MARK: - Paths, mirrors DesktopAppPathProvider / MacosPlatformUserDataPathProvider

enum AppPaths {
    static var appSupport: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
    }

    static var userData: URL {
        appSupport.appendingPathComponent(Brand.dataFolder, isDirectory: true)
    }

    static var data: URL { userData.appendingPathComponent("data", isDirectory: true) }
    static var images: URL { userData.appendingPathComponent("images", isDirectory: true) }
    static var icons: URL { userData.appendingPathComponent("icons", isDirectory: true) }
    static var files: URL { userData.appendingPathComponent("files", isDirectory: true) }
    static var temp: URL { userData.appendingPathComponent("temp", isDirectory: true) }
    static var logs: URL { userData.appendingPathComponent("logs", isDirectory: true) }
    static var opengraph: URL { userData.appendingPathComponent("opengraph", isDirectory: true) }
    static var encrypt: URL { userData.appendingPathComponent("encrypt", isDirectory: true) }
    static var configFile: URL { userData.appendingPathComponent("appConfig.json") }

    static func ensureAllExist() {
        let fm = FileManager.default
        for url in [userData, data, images, icons, files, temp, logs, opengraph, encrypt] {
            try? fm.createDirectory(at: url, withIntermediateDirectories: true)
        }
    }
}

// MARK: - Config store, mirrors DesktopConfigManager + OneFilePersist

@MainActor
final class ConfigStore: ObservableObject {
    static let shared = ConfigStore()

    @Published var config: AppConfig {
        didSet { save() }
    }

    private init() {
        if let data = try? Data(contentsOf: AppPaths.configFile),
           let decoded = try? JSONDecoder().decode(AppConfig.self, from: data) {
            config = decoded
        } else {
            config = AppConfig()
        }
        AppPaths.ensureAllExist()
    }

    func update(_ keyPath: WritableKeyPath<AppConfig, Bool>, _ value: Bool) {
        config[keyPath: keyPath] = value
    }

    private func save() {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        guard let data = try? encoder.encode(config) else { return }
        try? data.write(to: AppPaths.configFile, options: .atomic)
    }
}

