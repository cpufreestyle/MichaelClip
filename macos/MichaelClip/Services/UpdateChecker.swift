import Foundation

// MARK: - Update check (macOS)
// Mirrors the Windows UpdateChecker: check only, never auto-download or
// replace the running bundle. Failures are silent — being offline must
// never make the app look broken.

struct UpdateInfo: Sendable {
    let available: Bool
    let version: String
    let releaseUrl: String
    let downloadUrl: String
    let checked: Bool

    static let none = UpdateInfo(available: false, version: "",
                                 releaseUrl: "", downloadUrl: "", checked: false)
    static let fresh = UpdateInfo(available: false, version: "",
                                  releaseUrl: "", downloadUrl: "", checked: true)
}

enum UpdateChecker {
    static let latestUrl = URL(string:
        "https://api.github.com/repos/cpufreestyle/MichaelClip/releases/latest")!
    static let releasesUrl = "https://github.com/cpufreestyle/MichaelClip/releases/latest"

    private static let session: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 6
        config.timeoutIntervalForResource = 8
        config.requestCachePolicy = .reloadIgnoringLocalCacheData
        return URLSession(configuration: config)
    }()

    static func check(currentVersion: String = Brand.version) async -> UpdateInfo {
        var request = URLRequest(url: latestUrl)
        request.setValue("MichaelClip-Updater", forHTTPHeaderField: "User-Agent")
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        do {
            let (data, response) = try await session.data(for: request)
            guard let http = response as? HTTPURLResponse,
                  (200...299).contains(http.statusCode) else { return .none }
            return parse(currentVersion: currentVersion, data: data)
        } catch {
            return .none
        }
    }

    static func parse(currentVersion: String, data: Data) -> UpdateInfo {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let tag = root["tag_name"] as? String else { return .none }

        guard isNewer(current: currentVersion, latest: tag) else { return .fresh }

        // A release with no macOS artifact is not actionable here: the tags on
        // this repo currently ship Windows-only zips, and pointing Mac users at
        // one is worse than saying they are up to date. Availability therefore
        // requires a mac asset, not merely a newer version number.
        guard let downloadUrl = macAssetUrl(in: root) else { return .fresh }

        let releaseUrl = (root["html_url"] as? String) ?? releasesUrl
        return UpdateInfo(available: true, version: tag,
                          releaseUrl: releaseUrl, downloadUrl: downloadUrl, checked: true)
    }

    /// First asset that is a macOS package (`.dmg` / `.zip` / `.pkg` whose name
    /// mentions mac). Windows / source assets must not be picked on Mac.
    private static func macAssetUrl(in root: [String: Any]) -> String? {
        guard let assets = root["assets"] as? [[String: Any]] else { return nil }
        for asset in assets {
            let name = ((asset["name"] as? String) ?? "").lowercased()
            let url = (asset["browser_download_url"] as? String) ?? ""
            let isPackage = name.hasSuffix(".zip") || name.hasSuffix(".dmg") || name.hasSuffix(".pkg")
            if !url.isEmpty, isPackage,
               name.contains("mac") || name.contains("darwin") || name.contains("apple") {
                return url
            }
        }
        return nil
    }

    static func isNewer(current: String, latest: String) -> Bool {
        guard let a = versionTuple(current), let b = versionTuple(latest) else { return false }
        return b > a
    }

    private static func versionTuple(_ text: String) -> (Int, Int, Int, Int)? {
        var core = text.trimmingCharacters(in: .whitespaces)
        if core.hasPrefix("v") || core.hasPrefix("V") {
            core = String(core.dropFirst())
        }
        core = core.components(separatedBy: "-").first ?? ""
        let parts = core.components(separatedBy: ".")
        guard parts.count >= 2 && parts.count <= 4 else { return nil }
        var nums = [0, 0, 0, 0]
        for (i, p) in parts.enumerated() {
            guard let n = Int(p) else { return nil }
            nums[i] = n
        }
        return (nums[0], nums[1], nums[2], nums[3])
    }
}
