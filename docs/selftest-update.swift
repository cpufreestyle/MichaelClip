// Self-test for UpdateChecker parse() / isNewer() logic.
//
// Compiles the REAL Services/UpdateChecker.swift alongside this file, so what
// we test is the delivered code — only Brand (a default argument) is stubbed.
//
// Run: swiftc docs/selftest-update.swift macos/MichaelClip/Services/UpdateChecker.swift -o /tmp/selftest-update && /tmp/selftest-update

import Foundation

// Minimal Brand stub — UpdateChecker.check() references Brand.version as a
// default argument; parse() and isNewer() never touch it.
enum Brand {
    static let version = "2.2.1"
    static let versionString = "2.2.1 (2544)"
}

var failures = 0
func check(_ name: String, _ ok: Bool) {
    print((ok ? "PASS " : "FAIL ") + name)
    if !ok { failures += 1 }
}

// --- version comparison ---
check("same version is not newer", !UpdateChecker.isNewer(current: "2.2.1", latest: "v2.2.1"))
check("v prefix ignored", UpdateChecker.isNewer(current: "2.2.1", latest: "v2.2.2"))
check("patch bump detected", UpdateChecker.isNewer(current: "2.2.1", latest: "2.2.3"))
check("minor bump detected", UpdateChecker.isNewer(current: "2.2.1", latest: "2.3.0"))
check("major bump detected", UpdateChecker.isNewer(current: "2.9.9", latest: "3.0.0"))
check("older tag loses", !UpdateChecker.isNewer(current: "2.2.1", latest: "2.1.9"))
check("prerelease suffix stripped", UpdateChecker.isNewer(current: "2.2.1", latest: "v2.2.2-beta.1"))
check("short version pads with zeros", UpdateChecker.isNewer(current: "2.2", latest: "2.2.0.1"))
check("garbage tag never prompts", !UpdateChecker.isNewer(current: "2.2.1", latest: "latest"))
check("empty current never prompts", !UpdateChecker.isNewer(current: "", latest: "9.9.9"))

func json(_ s: String) -> Data { Data(s.utf8) }

// --- newer release, mac asset preferred ---
let newer = """
{
  "tag_name": "v2.3.0",
  "html_url": "https://github.com/cpufreestyle/MichaelClip/releases/tag/v2.3.0",
  "assets": [
    {"name": "source.tar.gz", "browser_download_url": "https://x/source.tar.gz"},
    {"name": "MichaelClip-2.3.0-win-x64.zip", "browser_download_url": "https://x/win.zip"},
    {"name": "MichaelClip-2.3.0-mac.zip", "browser_download_url": "https://x/mac.zip"}
  ]
}
"""
let info = UpdateChecker.parse(currentVersion: "2.2.1", data: json(newer))
check("newer release available", info.available)
check("tag reported verbatim", info.version == "v2.3.0")
check("mac asset wins over others", info.downloadUrl == "https://x/mac.zip")
check("release page url kept", info.releaseUrl.hasSuffix("/v2.3.0"))
check("successful check is flagged", info.checked)

// --- no update ---
let old = UpdateChecker.parse(currentVersion: "2.3.0", data: json(newer))
check("older release -> no update", !old.available && old.downloadUrl.isEmpty)
check("fresh is checked, none is not", old.checked && !UpdateInfo.none.checked)

// --- mac asset formats ---
let dmg = UpdateChecker.parse(currentVersion: "2.2.1", data: json("""
{"tag_name":"v2.2.2","assets":[{"name":"MichaelClip-2.2.2-mac.dmg","browser_download_url":"https://x/a.dmg"}]}
"""))
check("dmg accepted, release url falls back to releases/latest",
      dmg.available && dmg.downloadUrl == "https://x/a.dmg"
      && dmg.releaseUrl == UpdateChecker.releasesUrl)

let noMac = UpdateChecker.parse(currentVersion: "2.2.1", data: json("""
{"tag_name":"v2.2.2","html_url":"https://x/r","assets":[{"name":"app-win.zip","browser_download_url":"https://x/w"}]}
"""))
check("newer but windows-only release is not offered on mac", !noMac.available && noMac.checked)
// The real v2.2.1 / v2.2.2 tags ship only a win-x64 zip; Mac must stay quiet.
let realTags = UpdateChecker.parse(currentVersion: "2.2.0", data: json("""
{"tag_name":"v2.2.2","html_url":"https://x/2.2.2","assets":[{"name":"MichaelClip-2.2.2-win-x64.zip","browser_download_url":"https://x/win.zip"}]}
"""))
check("current win-only releases never nag mac users", !realTags.available && realTags.checked)

// --- malformed ---
let proxy = UpdateChecker.parse(currentVersion: "2.2.1", data: json("<html>proxy error</html>"))
check("non-JSON (proxy page) ignored", !proxy.available && !proxy.checked)
check("missing tag ignored", !UpdateChecker.parse(currentVersion: "2.2.1", data: json("{}")).available)

check("endpoint is GitHub releases API",
      UpdateChecker.latestUrl.absoluteString
        == "https://api.github.com/repos/cpufreestyle/MichaelClip/releases/latest")

print(failures == 0 ? "ALL PASS" : "\(failures) FAILED")
exit(failures == 0 ? 0 : 1)
