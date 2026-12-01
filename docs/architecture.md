# MichaelClip 架构

## 总览

MichaelClip 是四端剪贴板同步工具：

- **macOS**：AppKit + SwiftUI，NSWindow 主窗口 + 状态栏托盘 + 全局快捷键 + 原生菜单栏
- **iOS**：SwiftUI，底部 Tab 布局，与 macOS 共享业务源码（MichaelClip/ 目录）
- **Android**：纯 Java（无 Kotlin、无 Gradle），Activity + 前台服务
- **Windows**：.NET 8 + WPF，侧边栏导航 + 四屏；同步层不引用 WPF，可在 macOS 上交叉编译测试

## Windows 端模块

| 模块 | 职责 |
|------|------|
| Models/SyncProtocol | wire DTO（SyncInfo/SyncAppInfo/…）、`PickBestHost`、TXT 分块 |
| Models/PasteModels | PasteData/PasteItem/PasteType，JSON 字段名即 wire 契约 |
| Sync/SyncServer | HttpListener，9 条路由，token 门禁，端口回退 13129→13134 |
| Sync/PairingClient | /sync/trust，appInstanceId 同时进 body 和 header |
| Sync/PairingCode | 6 位码，300s 轮换，5 次错锁 30s |
| Sync/PeerTokens | 每配对随机 token，常量时间比较 |
| Sync/KnownPeers | 已配对设备地址，按 deviceId 作键，支持地址自愈 |
| Sync/PasteRelay | 单跳 fan-out，排除 origin |
| Sync/MdnsBrowser | 自研 mDNS PTR 查询 + HTTP 取 SyncInfo（不用 PTR 里的 TXT） |
| Sync/KeyboardKeys | JNativeHook 编码键表 + Win32→JNH 翻译表 |
| Sync/ShortcutKeys | 十个快捷键动作、默认值、持久化、标签 |
| Sync/BroadcastDiscovery | UDP 广播兜底，与 Android/macOS 同协议；socket 复用、网卡信息缓存 30s |
| Sync/SubnetScanner | 第三层发现：扫本机 /24 的 13129/13130-34/49152-56，首次超时即跳过该主机剩余端口 |
| Services/ClipboardService | 事件驱动剪贴板监听（`AddClipboardFormatListener` + `WM_CLIPBOARDUPDATE`），注册失败退回轮询 |
| Services/GlobalKeyboardListener | WH_KEYBOARD_LL 全局钩子、粘贴抑制、编辑模式 |
| Services/ShortcutActions | 每个快捷键动作的处理器 |
| Theme | Dark/Light.xaml 资源字典 + ThemeManager（必须并入 `Application.Resources`，否则代码里取画刷为 null，文字不渲染） |
| Views | MainWindow 代码后置，四个屏幕；`--shot <png> [--screen name]` 把窗口渲染成 PNG 供验收 |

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

- Windows 的 mDNS 与别端不同：PTR 答案只给实例名，完整 SyncInfo 走 HTTP 取
  （macOS 的 NWListener 会把 additional 段压缩指针指进 rdata，无法按名字解析）
- macOS 通过 Bonjour（NetService 广播 + NWBrowser 浏览）自动发现设备
- Android 用固定端口 13129 + 前台服务，需 FOREGROUND_SERVICE_DATA_SYNC 权限
- iOS 只做客户端，不跑 sync server；Info.plist 必须声明 NSBonjourServices
  才能浏览 Bonjour，否则 browser 以 -65555 NoAuth 静默失败
- macOS 剪贴板用 NSPasteboard.changeCount，iOS 用轮询 md5，
  Windows 用 STA 线程轮询（剪贴板是 STA 资源，必须在 UI 线程读）
- 端口回退：macOS 能让 OS 指临时端口，Windows 的 HttpListener 不接受
  前缀写 0，所以是固定列表
- Windows 的 WPF 主题字典必须并入 **Application.Resources**，不能只挂
  Window.Resources：界面大量在代码里用 `Application.Current.Resources[...]`
  取画刷，取不到会返回 null，而 `TextBlock.Foreground = null` 时 WPF
  **完全不绘制文字**（表现为整块区域空白）
- Windows 端零 NuGet 依赖：`System.Text.Json` 是 net8.0 内置，
  `Microsoft.Extensions.DependencyInjection` 从未使用。构建用
  `dotnet build --no-restore -p:RestoreProjectStyle=None`
- 局域网 HTTP 一律禁用代理，见 `sync-protocol.md` 的发现机制章节

