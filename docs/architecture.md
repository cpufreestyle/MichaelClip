# MichaelClip 架构

## 总览

MichaelClip 是三端剪贴板同步工具：

- **macOS**：AppKit + SwiftUI，NSWindow 主窗口 + 状态栏托盘 + 全局快捷键 + 原生菜单栏
- **iOS**：SwiftUI，底部 Tab 布局，与 macOS 共享业务源码（MichaelClip/ 目录）
- **Android**：纯 Java（无 Kotlin、无 Gradle），Activity + 前台服务

## macOS 端模块

| 模块 | 职责 |
|------|------|
| MichaelClipApp | NSWindow 创建、启动流程、同步服务端口回退、窗口宽度策略 |
| Brand | 品牌常量（名称、bundleId、Team ID、链接） |
| L10n | 中英文双语键（tr(en, zh) 双参形式，95 个键） |
| TrayAndShortcuts | NSStatusItem 托盘 + CGEvent 全局快捷键 |
| MainMenuManager | 原生菜单栏 |
| Model | PasteData/PasteItem/PasteType/AppConfig 与 PasteStore |
| Services | PlatformService（沙盒容器路径+ConfigStore）、PasteboardService（changeCount 轮询+图片捕获） |
| Sync | Bonjour 发现、SyncServer（9 条路由）、ECDSA P-256 安全配对、PairingClient |
| Theme | 74 色令牌、语义色、设计令牌（主窗 700×600、侧栏 160、设置页 1000）、主题切换 |
| Views | 主窗 5 屏、设置 6 分区、设备配对、剪贴板列表、搜索窗 |

## Android 端模块

| 模块 | 职责 |
|------|------|
| core/SyncService | 前台服务，HTTP 13129，保活监听 |
| core/PasteStore | 剪贴板历史存储 |
| ui/MainActivity | 主界面：中文 UI、搜索过滤、类型胶囊 |
| ui/DevicesActivity | 设备发现与配对 |

## iOS 端模块

| 模块 | 职责 |
|------|------|
| MichaelClipIOSApp | App 入口、Tab 导航 |
| IOSPasteboardView | 剪贴板列表：搜索、类型胶囊（横向滚动） |
| IOSDevicesView | 设备发现列表，行点击进详情 |
| IOSDeviceDetailView | 配对码输入、配对、推送最新粘贴 |
| IOSSettingsView | 主题、剪贴板开关、端口、版本 |
| IOSPasteboardService | UIPasteboard 轮询（md5 去重 + 自身写入标记） |
## 平台差异

- macOS 通过 Bonjour（NetService 广播 + NWBrowser 浏览）自动发现设备
- Android 用固定端口 13129 + 前台服务，需 FOREGROUND_SERVICE_DATA_SYNC 权限
- iOS 只做客户端，不跑 sync server；Info.plist 必须声明 NSBonjourServices
  才能浏览 Bonjour，否则 browser 以 -65555 NoAuth 静默失败
- macOS 剪贴板用 NSPasteboard.changeCount，iOS 用轮询 md5

