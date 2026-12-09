# MichaelClip

MichaelClip（Michaelqiu 出品）是跨 macOS / iOS / Android 的剪贴板同步工具。原项目由
CrossPaste 启发，现已是完全独立的品牌与实现。

## 仓库结构

```
michaelclip/
├── macos/    # macOS + iOS（SwiftUI，一个 Xcode 工程两个 target）
├── android/  # Android（纯 Java，离线构建脚本）
├── docs/     # 架构与协议文档
└── README.md
```

## 构建

### macOS / iOS

```bash
cd "/Users/a1-6/AI Shared/repo/michaelclip-android/macos"
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelClip -destination 'platform=macOS' build
```
### iOS 模拟器 / 真机

```bash
# 模拟器
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelCliOS -destination 'platform=iOS Simulator,name=iPhone 17 Pro' build

# 真机（需要自动生成 provisioning profile）
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelCliOS -allowProvisioningUpdates -destination 'generic/platform=iOS' build
```

### Android

```bash
cd "/Users/a1-6/AI Shared/repo/michaelclip-android/android"
./build.sh
```

`android/build.sh` 完全离线：aapt2 → javac → d8 → zipalign → apksigner，
产物为 `android/build/michaelclip.apk`。需要本机已安装 Android SDK build-tools 36.0.0
与 android-36 platform，JDK 用 Homebrew openjdk 27（脚本自动处理）。

三端均已在本机真机验证通过（2026-10-20）。

## 品牌与标识

- App 名称：MichaelClip
- Bundle ID：com.michaelqiu.clip
- 同步端口：13129（Android 端）；macOS 端口回退逻辑见 macos/README.md
- Team ID：6U2DQJ6Z2N

所有用户可见的名称、ID、路径、链接集中定义在
macos/MichaelClip/Brand.swift 与 android/AndroidManifest.xml。

## 文档

- docs/architecture.md
- docs/sync-protocol.md
- macos/README.md
- [HANDOVER.md](HANDOVER.md) — 交接文档：已验证功能、已知问题、设计决策、下一步

