# MichaelClip

A cross-device clipboard sync tool for macOS and iOS, built on SwiftUI.

## Layout

```
MichaelClip/          shared Swift sources (both targets)
  Brand.swift           product name, bundle id, data folder, version, links
  Theme/ColorTokens.swift     the light/dark colour scheme
  Theme/SemanticTokens.swift  semantic groups + icon colours
  Theme/DesignTokens.swift    spacing, corner radii, window layout, typography
  Theme/ThemeStore.swift      light/dark/system resolution
  Model/Models.swift          PasteData / PasteItem / PasteType / AppConfig
  Model/PasteStore.swift      paste list + sample rows
  Services/PlatformService.swift  paths + config persistence
MichaelCliOS/          iOS app entry and screens
MichaelClip.xcodeproj/ both targets in one project
```

## Targets

- **MichaelClip** (macOS 14+) — 700x600 main window with a 160pt side menu, a
  search window whose height follows `searchWindowHeight`, native menu bar,
  tray, and global shortcuts.
- **MichaelCliOS** (iOS 16+) — bottom tab bar with Pasteboard, Devices,
  Settings and About.

## Build

```bash
# macOS
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelClip build

# iOS simulator
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelCliOS \
  -destination 'platform=iOS Simulator,name=iPhone 17 Pro' build
```

## Branding

Every user-visible name, identifier, path and link comes from
[Brand.swift](MichaelClip/Brand.swift).
Change the constants there and the whole app re-labels itself.

## Verified

- macOS: builds clean, runs, 700x600 window, sidebar switches all five screens,
  settings screen renders all six sections, native menu bar and tray present.
- iOS: builds clean, installs and launches on the iPhone 17 Pro simulator.

