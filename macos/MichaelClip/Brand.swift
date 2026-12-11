import Foundation

// MARK: - Brand identity
// Single source of truth for every user-visible name, identifier and path.
// Change these and the whole app re-labels itself.

enum Brand {
    /// Product name shown in the menu bar, window titles and About screen.
    static let name = "MichaelClip"

    /// Author line shown under the version in About.
    static let author = "Michaelqiu"

    /// Bundle identifier (reverse-DNS).
    static let bundleId = "com.michaelqiu.clip"

    /// Folder under Application Support that holds the database and cache.
    static let dataFolder = "MichaelClip"

    /// Tagline shown on the About screen.
    static let tagline = "跨设备剪贴板同步工具"

    /// Version shown in About and the update checker.
    static let version = "2.2.2"
    static let revision = "2544"

    /// Support destinations (replace with your own).
    static let homepage = "https://github.com/michaelqiu"
    static let issues = "https://github.com/michaelqiu/issues"
    static let supportEmail = "support@michaelqiu.com"

    /// Copyright line.
    static let copyright = "© 2026 \(author). All rights reserved."

    static var versionString: String { "\(Brand.version) (\(Brand.revision))" }
}

