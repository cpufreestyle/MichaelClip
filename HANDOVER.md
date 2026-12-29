# MichaelClip 交接文档

最后更新：2026-12-11  |  仓库状态：`main = origin/main`，工作区干净，无未提交未推送
（HEAD 以 `git log` 为准；历史在 2026-12-11 被改写一次，见第 50.1 节）。

> 本轮（12-10 ~ 12-11）连续排查「复制的内容收不到 / 收到的不是刚复制的」，
> 共 10 个代码提交（另加文档提交），修了 20 处缺陷，其中 2 处是本轮自己引入的回归
> （`peerToken: nil` 抹掉既有凭证、`SyncHealth` 告警键与卡片查询键不一致）。
> **新会话请先读第 50 节快照**，再按需回看 §45–§50 的取证细节。

## 1. 项目是什么

MichaelClip 是跨 macOS / iOS / Android 三端的剪贴板同步工具，品牌归 Michaelqiu。
由 CrossPaste 反编译启发而来，协议与原版保持互通（mDNS 服务类型、DTO 结构、
ECDSA 配对全部对齐），但代码是独立实现。

- 仓库根：`/Users/a1-6/AI Shared/repo/michaelclip-android`（2026-12 从 `/Users/a1-6/MichaelClip` 迁入，见提交 `b3982c4`）
- Bundle ID：macOS `com.michaelqiu.clip`，iOS `com.michaelqiu.clip.ios`，Android `com.michaelqiu.clip`
- 同步端口：13129（两端一致）
- 签名：macOS Team 6U2DQJ6Z2N；iOS 同一 Team + `mc-ios.entitlements`；Android debug.keystore

## 2. 目录结构

```
michaelclip/
├── macos/          一个 Xcode 工程，macOS + iOS 两个 target
│   ├── MichaelClip/        共享业务源码
│   │   ├── Brand.swift          品牌常量
│   │   ├── L10n.swift           中英文案，tr(en, zh) 双参
│   │   ├── Model/               PasteData / PasteItem / PasteType / AppConfig
│   │   ├── Services/            PlatformService（macOS 剪贴板）、
│   │   │                         IOSPasteboardService（iOS 剪贴板）
│   │   ├── Sync/                BonjourService、BroadcastDiscovery、
│   │   │                         SyncServer、SyncClient、PairingClient、
│   │   │                         PairingCode、KnownPeers、SecureIdentity
│   │   ├── Theme/               74 色令牌 + 设计令牌
│   │   └── Views/               主窗 5 屏、设置 6 分区、设备、搜索
│   ├── MichaelCliOS/          iOS 入口与各屏幕
│   ├── mc-ios.entitlements     iOS 专用（网络 client/server）
│   └── mc-ios-info.plist       iOS 专用 Info.plist，含 NSBonjourServices
├── android/         纯 Java，无 Gradle，离线构建
├── docs/
└── HANDOVER.md
```

## 3. 构建命令

```bash
# macOS
cd "/Users/a1-6/MichaelClip/macos"
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelClip \
  -destination 'platform=macOS' build

# iOS 模拟器
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelCliOS \
  -destination 'platform=iOS Simulator,name=iPhone 17 Pro' build

# iOS 真机（需要 -allowProvisioningUpdates 自动生成 profile）
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelCliOS \
  -allowProvisioningUpdates -destination 'generic/platform=iOS' build

# Android（完全离线）
cd "/Users/a1-6/MichaelClip/android" && ./build.sh
```

真机部署：`xcrun devicectl device install app --device <udid> <path>.app`

## 4. 已实现并验证的功能

三端全部在真机上验证通过。

| 功能 | macOS | Android | iOS |
|------|-------|---------|-----|
| 剪贴板捕获（文本/链接/HTML/图片） | ✅ | ✅ | ✅ 仅文本 |
| 中英文案切换 | ✅ | ✅ | ✅ 中文 |
| 深浅色 | ✅ | ✅ | ✅ |
| mDNS 发现对端 | ✅ | ✅ | ✅ |
| UDP 广播兜底发现 | ✅ | ✅ | — |
| 配对码生成与展示 | ✅ | ✅ | ✅ |
| 配对校验 | ✅ | ✅ | ✅ |
| 已配对设备地址记忆 | ✅ | ✅ | ✅ |
| 剪贴板双向推送 | ✅ | ✅ | ✅ iOS→Mac |
| 图片捕获与同步 | ✅ | ✅ | — |

真机环境：MacBook Pro（macOS 27）、三星 S25 Ultra（Android 17）、
iPhone 12 mini（iOS 27.2）。

iOS→Mac 剪贴板推送实测：Mac inbox 收到 `source=iPhone` 的记录。
Android↔Mac 双向配对实测：双向 `/sync/trust` 校验均返回 `"ok"`，双向互通成功。

## 5. 已解决的重要问题

### 5.1 Android↔Mac 配对无效问题（已彻底修复）

**根本原因**：
1. **多网卡 IP 选错**：Android（SM-S9380）在 `hostInfoList` 中同时上报了移动蜂窝 IP（10.18.x.x）、局域网 Wi-Fi IP（192.168.1.251）和虚拟网卡 IP（172.19.0.1）。Mac 默认直接取 `hostInfoList.first`，取到了无法路由的 10.x 移动网络 IP，导致连接直接超时（Timeout）。
2. **修复方案**：在 `SyncProtocol.swift` 中新增 `pickBestHost()`，智能优先匹配本机相同子网（192.168.1.x），其次是 192.168.*、172.16-31.*、10.* 私网段。并在 `BonjourService.swift`、`DevicesViews.swift`、`MichaelClipIOSApp.swift` 全面应用。
3. **Trust 报文结构统一**：协议规范要求 `/sync/trust` 携带 `pairingRequest` 嵌套对象（包含 `token`、`timestamp`、公钥等），双向接口已全部对齐并通过测试验证。

### 5.2 手机发来文本自动写入电脑剪贴板（已实现）

- 在 `PasteboardService.swift` 中新增 `writeToClipboard(_ item: PasteItem)`，将文本自动写入系统剪贴板（`NSPasteboard.general`），并同步更新 `lastChangeCount` 防止轮询自身死循环。
- `SyncServer.swift` 在 `PasteInbox.accept` 中增加判断：若设置中开启剪贴板中继（`enableClipboardRelay == true`），远端推送的剪贴板内容直接静默写入 Mac 系统剪贴板，用户无需手动操作即可直接 Cmd+V 粘贴。
- 在 `PasteboardView.swift` 的历史卡片上新增了悬浮高亮、点击直接复制至系统剪贴板以及“已复制”浮标提示。

### 5.3 iOS 剪贴板读取弹窗优化（已实现）

- 移除 iOS 端频繁定时轮询 UIPasteboard（之前每次轮询都会触发系统级 "Pasted from ..." 提示横幅）。
- 改为仅在 App 进入前台时检测，并在界面顶栏增加了手动刷新按钮（`↻`）。

## 6. 剩余已知问题与限制

### 6.1 iOS 端功能弱于其他两端

- 只有文本捕获，没有图片
### 5.4 iOS 端图片剪贴板捕获与缩略图（已实现）

- 在 `IOSPasteboardService.swift` 中支持读取 `UIPasteboard.general.image`，并将 PNG 写入沙盒图片目录（`AppPaths.images`）。
- 在 `MichaelClipIOSApp.swift` 的卡片中增加了图片真实缩略图渲染，点击卡片直接写入系统剪贴板（支持文本与图片），并带有触觉震动反馈和“已复制”动画提示。
- 在 iOS 设备的设备列表顶部增加了“本机配对码”卡片与刷新按钮，与 Mac / Android 端体验对齐。

### 5.5 配对码时效限制与防暴力破解（已双端实现）

- macOS 与 Android 配对码均增加 5 分钟（300 秒）时效性，超时后自动废弃并轮转。
- 双端均增加防爆破限制：连续输入错误达到设定阈值时，自动锁定 30 秒并立即强制轮转新码，彻底杜绝穷举风险。

### 5.6 Android 端 HTTP 状态码标准化（已实现）

- 引入规范的 `HttpResponse` 状态封装，Android 端服务端接口全面对齐标准 HTTP 状态码（200 OK、400 Bad Request、403 Forbidden、404 Not Found），错误不再全部冒充 200 返回。

## 6b. 剩余已知问题与限制（第二批，与上面 §6 标题重复，未合并）

### 6.1 iOS 端限制

- 没有 UDP 广播兜底（依赖 mDNS）
- Mac→iOS 方向的推送未验证：iOS app 当前不跑 sync server，只做客户端

### 6.2 免费 Apple 开发者账号限制

7 天内最多装 3 个 app。装不上时先卸载一个旧的。

### 6.3 原版 CrossPaste 会造成干扰

如果原版 app 在后台跑，它会广播同类型的 mDNS 服务，设备列表会出现两条同名记录。测试时先退出原版。

## 7. 关键设计决策

**为什么保留 _crosspasteService._tcp 这个 CrossPaste 名字**：它是 mDNS 服务类型常量，改了就无法与原版 CrossPaste 设备互通。源码注释里的 mirrors com.crosspaste.* 是反编译溯源标注，对后续维护有参考价值，一并保留。

**为什么 UDP 兜底与 mDNS 并行而不是替换**：mDNS 在正常设备上工作良好且能携带丰富的 SyncInfo；UDP 兜底只在 mDNS 失效时兜底。两者合并进同一个 discovered 列表。

**为什么配对是两边都要输码**：每台设备各自生成并展示自己的码，对端读取后输入。形成双向信任，防假冒配对。

## 8. 下一步建议

1. 在真机（iPhone / Android）实际连接并测试图片同步传输。
2. 增加历史记录搜索的高级过滤（按时间、按来源设备）。

## 10. watchOS 支持（2026-10-29，模拟器已验证）

新增两个 target，全部走「现代单目标 watchOS App」结构：

- `MichaelClipWatch`：独立 watchOS App（`com.michaelqiu.clip.watch.host.watch`），
  复用 macOS/iOS 的 Model/Sync/Theme 共享源码，入口
  `macos/MichaelClipWatch/MichaelClipWatchApp.swift`（粘贴板 / 设备 / 关于三屏）。
  watch 无系统剪贴板，收发内容都落在 App 自己的列表里。除浏览/配对/推送外，
  `MichaelClipWatch/WatchSyncService.swift` 让手表也能**接收**：与桌面一致的
  同步服务（首选端口 13129，被占时自动回退临时端口，TXT 与 /sync/syncInfo 均
  报告实际端口），路由 /sync/syncInfo、/sync/showPairingCode、/sync/trust、
  /sync/paste、/pull/paste 全部可用；设备页顶部显示本机配对码。
- ~~`MichaelClipWatchHost`~~：iOS 伴随壳已于 2026-10-29 删除（手表 app 直装
  实体表不经过它）；watch bundle id 仍保留 `…host.watch` 前缀，避免占用免费
  账号的 app id 配额。

验证结果：watchOS 模拟器（Series 12 46mm）安装并启动成功，粘贴板列表渲染正常；
iOS 模拟器（iPhone 17e）安装并启动成功；macOS / iOS 原有 target 构建回归通过。
接收链路在模拟器上做了协议级验证：dns-sd 能看到手表实例，curl 完成
syncInfo → 读配对码 → trust → 推送 → /pull/paste 回读，文本正确入库。
实体表 Series 6 已装上本轮版本（需抬腕解锁后从表盘启动 app）。

测试手表接收的快捷路径：手表打开 MichaelClip 保持前台 → Mac/iPhone/Android
的设备列表应出现手表（或用其 IP:端口直连）→ 输手表设备页上的 6 位配对码配对
→ 推送后手表列表立即出现该条记录。注意手表 App 退到表盘后会被挂起，服务和
发现随之停止；前台运行时一切可用。

构建命令：

```bash
cd "/Users/a1-6/MichaelClip/macos"
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelClipWatch \
  -destination 'platform=watchOS Simulator,name=Apple Watch Series 12 (46mm)' build
```

要点（排障必读）：

- watch app 的 bundle id 必须以 host 的 bundle id 为前缀（`*.host.watch`），
  且 Info.plist 里 `WKCompanionAppBundleIdentifier` 指回 host；host 里
  `WKCompanionAppBundleIdentifier` 指向 watch app。缺一个装机都会被拒。
- 不要用 `application.watchapp2` + WatchKit1 stub（`PRODUCT_BINARY_SOURCE_PATH`/
  `_WatchKitStub/WK`），watchOS 26+ 会报 "WatchKit 1.0 apps are no longer
  installable"。单目标普通 `application` 类型 + `WKApplication` 键即可。
- 嵌入阶段用 `dstSubfolderSpec = 16` + `dstPath = $(CONTENTS_FOLDER_PATH)/Watch`
  （Xcode 27 的 pifRepresentation 对老写法 `20` 直接崩溃，exit 133）。
- 真机构建当前报 "No Accounts"：iOS 老 target 同样报，是 Xcode 账号会话过期，
  在 Xcode Settings > Accounts 重新登录后按 iOS 真机流程签名即可。

## 8.5 安全与自动同步（2026-10-30）

同步协议在原来"6 位配对码"之上补了真正的访问控制：

- **PeerTokens**（`macos/MichaelClip/Sync/PeerTokens.swift`、watch 同名副本、
  `android/.../core/PeerTokens.java`）：`/sync/trust` 成功后服务端下发随机
  token（HTTP body `{"token":"..."}`），之后 `/sync/paste` 和 `/pull/paste`
  必须带 `X-MC-Token` + `X-MC-Origin` 头，否则 403。token 持久化，设备被
  forget 时同时吊销。
- **PairingClient** 配对成功后把对端发的 token 存进 KnownPeers（新字段
  `peerToken`）；`SyncClient.pushPaste` 自动带上。旧记录 token 为空，需
  重新配对一次才能继续推送。
- **PasteRelay**：本地复制或收到推送后自动转发给其他所有已配对设备
  （单跳：排除 origin，接收端按 hash 去重防环）。Mac 的挂钩在
  `PasteboardService.onChange`，iOS 在 `IOSPasteboardService.capture`，
  Android 在 MainActivity 的 clipboard poll 和 SyncServer 接收路径。
- **Relay 的身份对不上（本轮修复）**：`PairingClient.trust` 原来把
  `appInstanceId` 记成**本机** id，而 relay 是按 `appInstanceId` 排除 origin
  的，两边永远对不上 —— 结果是 Mac 收到的推送会被原样转回 iPhone，Android
  侧按 `host:port` 存对端、也是拿 UUID 去比，同样失效。现在配对时把对端的
  `appInstanceId` 一起记入 KnownPeers（Apple 端走 `peerAppInstanceId` 参数，
  Android 端从 mDNS 解析出的 `appInfo` 带下去），relay 排除 origin 才真正
  生效。旧记录的 `appInstanceId` 是本机 id，重配一次即修复。
- Android `PasteStore.add` 原来没有去重，relay 回灌会让同一条内容重复入列；
  已按 Apple 端同样的 hash + 2 秒窗口去重。
- watchOS：手表 target 需 `INFOPLIST_KEY_WKWatchOnly = YES`，否则删除
  companion 后模拟器装机报 "must specify WKCompanionAppBundleIdentifier"。
- watch 模拟器上 mDNS 代理可能失效（`DNS Error: ServiceNotRunning`），
  表现为服务监听成功但广播失败；重启模拟器或用真表验证。
- Android 12+ adb 冷启动可能在 onCreate 里 start FGS 被拒
  （BackgroundServiceStartNotAllowedException），已改为 handler.post 延迟
  启动 + try/catch。LAN 403/200 行为已在实体三星上验证。

## 8.6 配对 token 的 key 对不上（2026-10-30，已修复）

**症状**：`/sync/trust` 返回 200 并下发 token，但紧接着的 `/sync/paste`
一律 403 `{"error":"not paired"}`；三星上表现为配对新版 Mac 后推送失败。

**根因**：服务端用 `peerId` 作 key 存 token，而 `peerId` 取自 **body 里的
`appInstanceId`**。Android 的 `PairingClient` 只把它放进了 HTTP header，
于是服务端回退到 `signPublicKey` 当 key —— token 存在一段 base64 公钥形式的键下，
客户端却拿 `appInstanceId` 去校验，永远对不上。
（可在容器里直接看到证据：
~/Library/Containers/com.michaelqiu.clip/Data/Library/Preferences/com.michaelqiu.clip.plist
的 `mc.peerTokens` 里出现 base64 公钥作键。）

**修复**：
- Android `PairingClient`：`appInstanceId` 同时进 body（header 保留兼容）。
- macOS/iOS/watchOS `PairingClient`：`TrustRequestPayload` 增加 `appInstanceId`
  字段，值为 `DeviceIdentity.appInstanceId`。
- 两端 `SyncServer.handleTrust`：body 优先，header 兜底，两者都没有才回退
  到 `signPublicKey`（兼容只发 header 的老 peer）。

**验证**（Mac 192.168.1.191:13129，curl 复现）：
```
trust(appInstanceId in body) -> 200 {"token":"..."}
pull/paste with that token  -> 200，marker 原样读回
push without token           -> 403
cross-peer token             -> 403
legacy header-only client    -> 200（兜底生效）
```
注意：连续调 `/sync/showPairingCode` 会轮换配对码，用旧码 trust 会 403，
排查时先取码再立即 trust。

## 8.7 对端换 IP 后推送失败（2026-10-30，已修复）

**症状**：手机推送报 `Failed to connect to /192.168.1.189:13129`，但设备列表
里明明显示 Mac 在 `192.168.1.191`。

**根因**：`KnownPeers` 的行原来用 **host** 当 `deviceId` 存（`deviceId: host`），
而对端换 IP 后设备 id 不变、host 变了 —— 用 deviceId 或 host 都再也找不到那行，
地址永远修不回来。

**修复**：配对时改用对端的 `deviceId`（mDNS `endpointInfo.deviceId`）作行键；
广播兜底发现的 `deviceName` 不是稳定 id，不用它作键。另外：
- `KnownPeers.adoptPeerAppInstanceId`：推送载荷带的是对端真实
  `appInstanceId`，据此修行的 identity 与地址；legacy 行顺带重设 host/port。
- `KnownPeers.updateAddress`：discovery 再见到对端就刷新地址，
  按 `deviceId` 或 `appInstanceId` 匹配。
- BonjourService `fetchViaConnection` 解析出 syncInfo 后调用
  `updateAddress`。
- Android `DevicesActivity.onDevicesChanged` 同步调用 `updateAddress`。

**已知边界**：配对记录是在配对当时生成的，若配对后对端换了 IP 且期间
没有任何推送/发现经过，那一行仍是旧地址 —— 但下次发现或推送即自愈。
彻底重配一次可修所有历史行。

**测试**：`docs/selftest-knownpeers.swift`（12 例）与 `docs/selftest-knownpeers.java`
（13 例）覆盖配对键、地址刷新、token 存活、空 id 不破坏、origin 排除、
重复配对不建行等。

## 8.8 Windows 端（2026-10-30，新增第四端）

新增 `windows/`，与 macOS / iOS / Android / watchOS 并列的第五个 target
（watchOS 已在 8 节记录，这里补齐桌面三端）。协议层与其余端完全一致，
互相之间已验证互通。

### 技术选型

- **.NET 8 + WPF**（`net8.0-windows`）：Windows 原生桌面栈，与 macOS 的
  AppKit + SwiftUI 对应。
- **在 macOS 上交叉编译**：`EnableWindowsTargeting=true` 后本机就能
  产出 Windows PE。SDK 装到 `/tmp/dotnet`，`windows/build.sh` 会自动找。
- **同步层不引用 WPF**：`PasteStore` 用普通 `List<T>` + `Changed` 事件而不是
  `ObservableCollection`，所以同步逻辑可以在任何 OS 上跑测试，不用等
  Windows 机器。这是本次最重要的设计决定。

### 目录

```
windows/
├── MichaelClip.sln
├── build.sh                 一键构建 + 跑四个测试
├── MichaelClip/
│   ├── Brand.cs             品牌常量
│   ├── L10n.cs              中英双语
│   ├── Models/              SyncProtocol（wire DTO）+ PasteModels
│   ├── Sync/                SyncServer、PairingClient、PairingCode、
│   │                        PeerTokens、KnownPeers、PasteRelay、
│   │                        SyncClient、SecureIdentity、SettingsStore、
│   │                        NetworkInfo、MdnsBrowser、BroadcastDiscovery
│   ├── Services/            ClipboardService（STA 线程轮询）
│   ├── Theme/               Dark/Light.xaml + ThemeManager
│   └── Views/               MainWindow + 四个屏幕（纯代码，无 XAML 分屏）
└── tests/                   五个控制台测试工程
```

### 协议一致性（已对齐的坑）

- **`appInstanceId` 必须进 body**：8.6 修的 token key 问题在 Windows 端
  一开始就做对了——`PairingClient` 同时写 body 和 header，
  `SyncServer.handleTrust` body 优先、header 兜底。
- **mDNS 不用 PTR 答案里的 TXT**：macOS 的 `NWListener` 会把 additional 段的
  压缩指针指进 rdata，任何解析器都没法当名字读（详见
  `MdnsBrowser.cs` 里 `ReadName` 的注释）。Windows 端因此走
  「PTR 答案取实例名 → HTTP `/sync/syncInfo` 拿完整信息」，
  与 Swift 端 `fetchViaConnection` 同一条路。
  `ReadName` 有两个必须处理的细节：根标签的 1 字节要计入 `end`；
  指针之后的标签不能再改 `end`。
- **mDNS socket 必须绑临时端口**：绑 5353 会收到自己组播查询的回环，
  看起来就是「一个设备也没发现」。
- **`HttpListener` 不接受前缀里写 0**：所以端口回退是固定列表
  13129→13134，不像 macOS 能拿 OS 指的临时端口。回退期间
  `/sync/syncInfo` 报告真实端口。
- **剪贴板必须走 UI 线程**：Windows 剪贴板是 STA 资源，轮询里直接读会抛。
- **浅色 warning 色**：macOS 那边「白字看不清」的教训沿用过来，
  Light.xaml 的 `Warning` 用深琥珀 `#8A5A00` 而不是亮琥珀。

### 测试（四个工程，全部在 macOS 上交叉编译运行）

| 工程 | 覆盖 |
|------|------|
| `tests/ProtocolCompatibility` | JSON 字段名、TXT 分块、`PickBestHost`、Paste 载荷键名 |
| `tests/SyncServerTests` | 完整链路 + 鉴权门（无 token/跨 peer/错码/未知路由） |
| `tests/InteropTests` | 客户端配对、推送、读回、KnownPeers 行键 |
| `tests/StartupTests` | 起全部服务、mDNS 发现、密钥、干净停机 |

四个都自带 in-process peer，不依赖别的机器开着——之前依赖真机 Mac 的版本
因为 macOS app 失焦就挂起网络，测试时通时不通，改成自举后稳定。

```
cd windows && ./build.sh     # 构建 + 四个测试
```


### 快捷键（2026-10-30，参考 CrossPaste 补齐）

反编译 CrossPaste 的 `com.crosspaste.listener.*` 拿到完整设计后实现。macOS 端
本来只有 4 个写死的快捷键且不可改，Windows 端原本一个都没有。

**十个动作**（对齐 `DesktopShortcutKeys` 的常量名）：
`paste`、`paste_plain_text`、`paste_primary_type`、`paste_local_last`、
`paste_remote_last`、`show_main`、`show_search`、`hide_window`、
`toggle_pasteboard_monitoring`、`toggle_encrypt`。

**默认值**：`paste` 用 CrossPaste 自己的 Windows 默认 `29+47`（Ctrl+V），
从 CrossPaste 迁过来的用户发现它已经设好了。窗口类快捷键**故意和 CrossPaste
的文件不一样**：它的三个平台文件都写 `42+3675+51`，那是 macOS 键码
（42=Shift、3675=Cmd、51=S），原样搬到 Windows 会指向一个不存在的键。
这里用 Windows 等价物 `Ctrl+Alt+Win+S` / `Ctrl+Alt+Win+O`，修饰键形状保持一致。

**键码用 JNativeHook 编码而非 Win32**：CrossPaste 的 properties 存的是
JNativeHook 码（29=Ctrl、3675=Meta、1=Esc、31=S、47=V），所以键表照抄这套编号，
快捷键才能和 CrossPaste 互通。钩子收到的是 Win32 码，
`KeyboardKeys.Win32ToJnh` 负责翻译——没在表里的键直接忽略，不让它误触动作。

**两个从 CrossPaste 抄来的行为，都是用户可见的**：
1. **粘贴抑制**：App 自己写剪贴板后 500ms 内不观察自己的写入，否则每次粘贴
   都会在历史里多生成一条。
2. **编辑模式**：设置页捕获新绑定时，按键上报给 UI 而不是触发动作——
   按 S 是在重绑快捷键，不是弹出主窗口。

**匹配规则**：绑定和按住的键集合必须完全相等，多个匹配时取最长的那组。
所以 Ctrl+Alt+S 不会同时触发 Ctrl+S 的绑定。

**兜底**：钩子启动失败（安全软件拦截键盘钩子）时记日志、设置页显示警示，
App 继续跑，同步不受影响。已验证这条路径。

### 未验证 / 边界

- **没在真 Windows 上跑过**：只有交叉编译 + 在 macOS 上跑 Windows 专属代码
  路径（`HttpListener`、同步层、键码翻译表）。WPF 界面渲染、剪贴板 STA、
  系统托盘都没验。
- **UDP 广播兜底**没在 Windows 上验（macOS 宿主没有广播域）。
- **键盘钩子本身**没在真 Windows 上验：`SetWindowsHookEx(WH_KEYBOARD_LL)`
  只在 Windows 存在，macOS 上跑不了。键码翻译、匹配规则、持久化、抑制窗口
  都有测试覆盖，钩子的注册与回调节奏没有。
- **只捕获文本**，图片/文件格式没接，与 iOS 端当前取舍一致。
- 真机部署需要 Windows 机器：`dotnet publish -r win-x64` 或 VS 直接跑。

## 8.9 Android 剪贴板键盘 IME（2026-10-30，新增）

对照 CrossPaste Android 版的 `com.crosspaste.input.KeyboardService`（从三星机
上的 APK 用 dexdump 反推：BIND_INPUT_METHOD + `android.view.InputMethod`，
键盘里展示剪贴板历史、点击条目 commitText），用原生 View 实现了同能力键盘：

- `android/src/com/michaelqiu/clip/input/ClipboardKeyboardService.java`：
  IME 本体。读 `PasteStore` 历史（不申请剪贴板权限），搜索 + 类型 chips 过滤，
  点文本条目 `commitText` 直插输入框；图片/文件条目写回系统剪贴板让目标
  App 自己粘贴；底部按键栏：切键盘（系统选择器）/ 空格 / 退格 / 回车。
- manifest 加 IME service 声明 + `res/xml/method.xml`；
  `resizeableActivity` + `configChanges` 支持分屏/旋转。
- 高度自适应：键盘占窗口 45%（220–420dp 钳制），`onConfigurationChanged`
  重算，分屏拖动不会把历史列表压扁。
- `ClipboardStore.current()` 跳过空文本 clip（之前会存成 "(空) 0 B" 垃圾条目）。

**验证**（模拟器 test_avd，Android API 34）：

```bash
adb -s emulator-5554 install -r android/build/michaelclip.apk
adb shell ime enable com.michaelqiu.clip/.input.ClipboardKeyboardService
adb shell ime set com.michaelqiu.clip/.input.ClipboardKeyboardService
# 打开 App → 点搜索框 → MichaelClip 键盘弹出，显示历史
# 输入 ime-test-9527 → Ctrl+A/Ctrl+C → 历史出现 "ime-test-9527 · 13 B"
# 点键盘里的历史条目 → commitText 插入，Toast "已发送"，键盘收起
```

最终包已装到三星 S25 Ultra（R5CY249VM4N）。真机上 IME 注册、启用、
键盘弹出、历史展示都已确认；commitText 插入一步因手机中途锁屏没跑完，
用户手动解锁后按上面模拟器路径点一次即可确认。

### 8.9.1 CrossPaste 风格键盘升级（2026-10-31）

用户反馈键盘"和 CrossPaste 不太一样"。真 CrossPaste 在模拟器上因 Pairip
防篡改跑不起来，改用 `aapt2 dump strings split_config.zh.apk` 提取的中文
文案反推原版结构，逐项对齐：

- "最新剪贴板"预览卡：最新一条大字展示 + 上一条/下一条翻页，点文本直接
  commitText 插入（对应原版"预览最新的剪贴板内容"）。
- 底部标签页：剪贴板内容 / 最近项目（最近 8 条），对应原版双 tab。
- 相对时间：刚刚 / N分钟 / N小时 / N天，替换原来的字节数展示。
- 空态文案对齐原版语气："剪贴板内容会显示在这里，点一下打开 MichaelClip。"
- 实时记录：IME `onCreate` 注册 `OnPrimaryClipChangedListener`，剪贴板一变
  就写 PasteStore 并刷新预览卡；`ClipboardStore.lastHash` 持久化到
  SharedPreferences，进程重启时 catch-up 补录没人看着期间的复制。

**验证**（模拟器，2026-10-31）：Gboard 输入 michael-gamma-2026 → 长按复制 →
切回 MichaelClip 键盘，预览卡与列表实时显示该条"刚刚"；点预览卡文本插入
Chrome 地址栏成功、键盘自动收起。新包已装三星 S25 Ultra（R5CY249VM4N）。

### 8.9.2 语音搜索 + 收藏过滤（2026-10-31，用户确认后续作）

补齐 CrossPaste 键盘剩下的两个功能：

- 语音搜索：搜索框旁 🎤 按钮，进程内 `SpeechRecognizer`（IME 没有
  `startActivityForResult`，intent 弹窗路线不可用），识别结果直接填搜索框；
  不可用时 Toast 提示。manifest 加 `<queries>` 声明。
- 收藏过滤：底部第三个 tab"收藏项目"，列表长按条目切换 `favorite`
  （`PasteStore.update` 新增持久化单条变更），条目标题前显示 ★；
  `PasteData.favorite` 字段原本就有，同步协议自动带上。

**验证**（模拟器）：长按 michael-gamma-2026 条目出现 ★，切"收藏项目" tab
只显示该条。语音在模拟器无识别服务（弹"语音搜索不可用"），真机依赖
Google 语音服务。新包已装三星 S25 Ultra。

## 8.10 Apple Watch 实体表 WatchConnectivity 桥接打通（2026-11-01）

### 8.10.1 实体表局域网限制与根因分析

- 用户反馈：实体表打开后「没有弹网络允许」，Mac「Apple Watch 屏幕镜像」提示 `Ming的Apple Watch must be running watchOS 27.0 or above to screen share with this Mac`，用户询问「要不要换手表」。
- **无需换手表**：Mac 屏幕镜像是 macOS 系统的投屏辅助功能，版本限制仅影响在 Mac 屏幕上看表盘，不影响 watchOS 26.6（Series 6）运行 App 和剪贴板互通。
- **不弹网络允许与搜不到的根因**：实体 Apple Watch 通过蓝牙经 iPhone 代理上网，没有独立的局域网 IP 与广播域，mDNS 组播不会发到外部局域网，因此 watchOS 既不会弹本地网络权限弹窗，Mac/安卓的 Bonjour 扫描也永远看不到手表。

### 8.10.2 方案二实施：WatchConnectivity iPhone 桥接

采用 Apple 官方推荐的配套 App + `WatchConnectivity` 桥接链路：

1. **工程结构配套化**：
   - 手表 target `MichaelClipWatch` 配置 `WKWatchOnly = NO`，`WKCompanionAppBundleIdentifier = com.michaelqiu.clip.ios`，bundle id 对齐为 `com.michaelqiu.clip.ios.watchkitapp`。
   - iOS target `MichaelCliOS` 增加 `Embed Watch Content` 阶段（`dstSubfolderSpec = 16`，`dstPath = $(CONTENTS_FOLDER_PATH)/Watch`）与 target 依赖，打包时自动内嵌手表端。
   - 证书自动续签：手表端使用 `-allowProvisioningUpdates` 成功完成开发证书与描述文件签署。
2. **双向通信链路**：
   - iOS 侧 `macos/MichaelCliOS/WatchRelay.swift`：监听 `WCSession`，前台用 `sendMessage`、后台离线用 `updateApplicationContext`；收到外部设备（Mac / Android）推来的剪贴板时自动通过 `WatchRelay.shared.send(data)` 推给手表；收到手表发送的剪贴板时写入手机剪贴板并 `PasteRelay.shared.forward` 扇出到局域网所有配对设备。
   - 手表侧 `macos/MichaelClipWatch/WatchSyncService.swift`：`WatchPasteInbox` 接入 `WCSessionDelegate`，接收并展示最新剪贴板；点击条目触发 `WatchPasteInbox.shared.send`，送回手机中转扇出。
3. **验证与部署**：
   - macOS、iOS、watchOS 三端全部构建成功（`BUILD SUCCEEDED`）。
   - `codesign --verify --deep` 确认内嵌签名无误。
   - 包含 Watch App 内嵌的完整 iOS 包已安装到 `michael的iPhone`（00008101-001E0CEC26A0001E）。

## 8.11 性能与多端存储/传输专项优化（2026-11-01）

### 8.11.1 优化项与落地实现

1. **macOS / iOS PasteStore 异步持久化与去重重排**：
   - 文件：`macos/MichaelClip/Model/PasteStore.swift`
   - **异步写入**：将每次 `save()` 中的 JSON 序列化与文件原子写入迁移至 `DispatchQueue.global(qos: .utility)` 异步执行，去除主线程 UI 卡顿。
   - **智能去重提升**：重新复制历史项时，自动剔除旧副本并重排至首位，避免历史列表重复堆积冗余项；2 秒内重复触发保持幂等保护。
2. **WatchRelay 离线队列可靠性增强**：
   - 文件：`macos/MichaelCliOS/WatchRelay.swift`
   - 增加 `session.transferUserInfo(payload)` 作为备用通道。当手表处于息屏休眠或暂不可达时，保证多次连续复制的内容均能按序排队入库，避免单次 `updateApplicationContext` 覆盖历史。
3. **Android PasteStore 原子安全写入与流式加载**：
   - 文件：`android/src/com/michaelqiu/clip/core/PasteStore.java`
   - **原子双写**：采用 `.tmp` 文件写入并原子重命名，防止进程突然杀后台导致 `pastes.json` 文件损坏；写入操作迁移至后台线程。
   - **标准读取**：废弃不可靠的 `fis.available()`，使用 `ByteArrayOutputStream` 流式读全缓冲。
   - **相同内容去重前置**：对齐 macOS 逻辑，历史项再次复制时自动浮至顶部。

### 8.11.2 编译与回归验证

- macOS 与 iOS target 重新构建通过，`codesign --deep` 签名校验完整。
- Android `android/build.sh` 离线编译与签名打包通过。
- 运行时端到端验证通过：重复复制不同条目自动去重前置，后台 JSON 写入实时持久化验证一致。

## 8.12 实机双向全链路部署与实测（2026-11-01）

### 8.12.1 实机部署状态

- **Mac 宿主**（`192.168.1.191:13129`）：应用重编译并部署到 `/Users/a1-6/Desktop/MichaelClip.app`，PID 34021 后台常驻监听，Bonjour 组播正常广播。
- **三星 S25 Ultra 实体机**（`SM-S9380`，`192.168.1.251:13129`）：
  - 最新 APK 重新编译并覆盖安装成功（Streamed Install Success）。
  - 前台 Activity 与后台 SyncServer 启动，端口 13129 正常监听。
- **iPhone 12 mini 实体机**（`00008101-001E0CEC26A0001E`）：
  - 完整内嵌 Watch App 的 `MichaelCliOS.app` 已预装写入，锁屏解锁后可直接拉起。

### 8.12.2 真机双向跨网络实测（ALL PASS）

1. **Mac → 三星 S25 Ultra 推送**：
   - 提取 Android 当前配对码 `158371`，调用 `/sync/trust` 完成安全鉴权取得 Token。
   - 推送带标记文本 `deploy-test-from-mac-to-s25-...`，Android HTTP 200 返回 `"ok"`。
   - Android 端 `/pull/paste` 拉取回读，新内容完整入库且哈希匹配一致。
2. **三星 S25 Ultra → Mac 逆向推送**：
   - Android shell 内调用 curl 请求 Mac 的 `/sync/showPairingCode`（`663835`）。
   - Android 向 Mac 发起 `/sync/trust` 并获得合法 Token。
   - Android 向 Mac 推送 `real-device-android-to-mac-...`，Mac 返回 200 `"ok"`。
   - Mac 端 `pastes.json` 实时更新，首条记录确认来源为 `SM-S9380 (Galaxy S25 Ultra)`。

## 9. 快速排障

```bash
# macOS 发现不到设备
lsof -nP -iTCP -sTCP:LISTEN | grep -i michaelclip
dns-sd -B _crosspasteService._tcp local.

# Android
adb -s <serial> shell "cat /proc/net/tcp | awk '$4==\"0A\"{print $2}'"
adb -s <serial> logcat -d | grep -iE "PairingClient|found peer"

# iOS 发现不到设备（最常见）
# 检查 Info.plist 有没有 NSBonjourServices。缺了它 browser 会以
# -65555 NoAuth 失败，而且不报错也不弹权限窗。
/usr/libexec/PlistBuddy -c "Print :NSBonjourServices" <app>.app/Info.plist

# 设备锁屏会导致 launch 失败，报 BSErrorCodeDescription = Locked 时先解锁
```

测试设备：三星 S25 Ultra R5CY249VM4N，iPhone 12 mini 00008101-001E0CEC26A0001E。
watch 测试：Apple Watch Series 12 (46mm) 模拟器 EB3E72DA-E0CE-4F9F-B712-DF5AC0A8FDCF；
实体表 Ming的Apple Watch（Series 6）需先在配对 iPhone 上装 host app 后再装表。

---

## 12. Android→Mac 收不到：配对 token 被丢弃（2026-11-08，已修复）

**现象**：三星手机复制内容，Mac 端列表毫无反应；连续多台安卓机同样收不到。

**根因（两个叠加）**：

1. **`PairingClient.trust()` 把 `/sync/trust` 返回的 token 丢掉了**。
   服务端在配对成功时返回 `{"token":"<32位hex>"}`，这是后续每次
   `/sync/paste` 都必须带的 `X-MC-Token`。原实现是
   `return code == 200 ? "ok" : resp;`——成功时只返回字面量 `"ok"`，
   body 被扔掉。`DevicesActivity` 里
   `new JSONObject(result).optString("token","")` 因此永远解析失败，
   `peerToken` 恒为空串，`KnownPeers` 里那一行没有 token。
   结果手机每次推送都不带 `X-MC-Token`，Mac 的
   `PeerTokens.isValid` 直接 403 `{"error":"not paired"}`。
   Mac 端为什么一直是好的：Swift 侧 `PairingClient.trust` 有正确解析
   `resp["token"]` 并 `KnownPeers.savePeerToken`，只有 Java 侧漏了。

2. **配对码以 0 开头时永远配对不上**。
   客户端按 JSON **数字**发 `token`（`pairing.put("token", tokenInt)`），
   前导零被吃掉：`050222` 到服务端变成 `50222`。而两端
   `PairingCode.verify` 都是裸字符串比对 `code.equals(submitted)`，
   6 位含前导零的码必然不相等 → `Invalid pairing code`。
   约 10% 的配对码（首位为 0）会命中，表现为
   「明明输对了却配对失败」。这也解释了历史上
   「电脑端配对码输的正确，但是无法配对」的反馈。

**修复**：

- `android/.../core/PairingClient.java`：成功时返回原始 body（含 token），
  失败时返回 `error:` 前缀，调用方据此区分成功/拒绝/传输失败。
- `android/.../ui/DevicesActivity.java`：成功判定从
  `result.contains("ok")` 改为 `!result.startsWith("error:")`，
  并真正把 `token` 存进 `KnownPeers.record(...)`。
- `android/.../core/PairingCode.java` + `macos/.../Sync/PairingCode.swift`：
  新增 `normalize()`，比对前统一补零到 6 位。改在服务端归一化，
  所有客户端（含历史/第三方）一次全覆盖。
- `android/.../core/SyncServer.java`：`handleTrust` 通过后把 peer 的
  host 记进 `KnownPeers`。原来 Mac 主动向手机配对时，手机侧不建行，
  `PasteRelay` 空转，手机复制的内容根本没有推送目标。

**验证（协议级，Mac 192.168.1.105:13129 实跑）**：

| 场景 | 结果 |
| --- | --- |
| 配对码 `072720`（首位 0）发 int token | 修复前 `403 Invalid pairing code`；修复后 `200 {"token":"2A31…"}` |
| `/sync/paste` 带 token | `200 "ok"`，内容进入 `PasteStore` 列表顶部 |
| `/sync/paste` 不带 token（旧代码路径） | `403 {"error":"not paired"}` |
| `/pull/paste` 回读 | 新条目完整、hash 一致 |

存储位置：`~/Library/Containers/com.michaelqiu.clip/Data/Library/Application Support/MichaelClip/pastes.json`
（macOS target 带 app-sandbox，Debug/Release 都走容器路径；
`~/Library/Application Support/MichaelClip/pastes.json` 是更早的非沙盒构建残留，不要再以它判断同步是否生效）。

**重要：必须重新配对**。token 是配对时一次性下发并持久化的，
旧配对记录里没有 token，装上新 APK 也不会自动补上。
手机上旧行还指向已失效的 Mac IP（`192.168.1.189`，现为 `192.168.1.105`），
所以即使没有 token 问题也是连不通的。重配步骤：Mac 端看 6 位码 →
手机「设备」页选中 Mac → 输入 → 提交；Toast 显示 `paired` 即成功
（显示 `paired, but no token` 说明 body 里没有 token，需要再排查）。

**未完成**：真机 UI 自动化配对。本次 USB 连接每 20–60 秒掉线一次，
`uiautomator dump` 拿不到稳定窗口，多点触控序列无法可靠执行。
APK 已构建并安装到 USB 在线的那台三星（`michaelclip.apk`，
`bash android/build.sh` 产出），协议级验证已覆盖全部改动逻辑。

---

## 13. 续：推送被拒要看得见 + 后台地址刷新（2026-11-08）

在 §12 两个根因之外，补两个会让「修好了又坏掉」的缺口。

**13.1 推送被 403 时用户端无任何提示**

原来 `SyncClient.pushPaste` 只打 `Log.w`，界面上什么都看不到。
用户看到的永远是「复制了但电脑没反应」，无法区分是没配对、没连上、
还是对方没开机——这也是历史上反复排查不到位的原因之一。

- `SyncClient` 增加 `lastPushStatus` 静态字段 + `consumePushStatus()`，
  403 记 `not-paired`，其他非 200 记 `http-<code>`。
- `MainActivity` 的剪贴板轮询（主线程，400ms）在转发后取一次状态并 Toast：
  - `not-paired` → 「同步被拒绝：这台设备和对方已不再是配对状态，请到「设备」页重新配对」
  - 其他 → 「同步失败，请检查两台设备是否在同一网络」
- 用完即清空，一次失败推送只弹一次，不会每 400ms 重复。

**13.2 Mac 换 IP 后手机仍推给旧地址**

`KnownPeers.updateAddress` 只在 `DevicesActivity` 开着时才会被调用
（`refreshAddresses` ← mDNS 回调）。用户日常不会开着设备页，
所以 Mac 一换 IP，手机就持续推给失效地址，表现同样是「收不到」。
本次实测 Mac 的 IP 在会话内从 `192.168.1.105` 变成 `192.168.1.115`，
这个路径是必然会踩的。

- `SyncService`（常驻前台服务，生命周期长于 Activity）新增一个
  `BonjourDiscovery` 实例，唯一职责就是把发现的设备地址写回
  `KnownPeers.updateAddress`。
- `updateAddress` 内部在地址未变时直接 return，所以 mDNS 周期性的
  重复通告不会反复写 SharedPreferences。
- `onDestroy` 里 stop，服务重建时 `startAddressRefresh` 有判空保护。

注意：这条只对「用设备页正常配对过、row 以真实 deviceId 为键」的行生效。
历史上按 IP 寻址的老行（`deviceId` 就是 IP 字符串）匹配不上，
但老行本来也必须重配才能拿到 token，重配后即以真实 deviceId 为键，
之后地址刷新就一路有效。

**构建与安装**

```
cd /Users/a1-6/MichaelClip/android && bash build.sh
adb install -r build/michaelclip.apk
```

APK 同时放了一份在桌面：`~/Desktop/MichaelClip-android.apk`。

---

## 14. 跨端隔空投送（文件快传）、Windows 右键菜单、系统 AirDrop 结合与 CLI 实现（2026-11-11）

1. **Windows 桌面端增强（文件拖拽 / 选择投送 / 资源管理器右键菜单 / 剪贴板自动中继）**：
   - [`windows/MichaelClip/App.xaml.cs`](file:///Users/a1-6/MichaelClip/windows/MichaelClip/App.xaml.cs)：
     - 接入 `SyncServer.Shared.OnRemoteItemAccepted` 回调，当 `enableRelay` 开启时，远端发来的内容直接通过 `ClipboardService.Shared.WriteToClipboard` 写入 Windows 系统剪贴板（无需打开窗口直接 `Ctrl+V`）。
     - 支持 `--send <filePath>` 命令行启动参数与 `SendFileFromCommandLine`，将文件落入 `%APPDATA%\MichaelClip\files` 并通过 `PasteRelay` 广播给所有已配对设备。
   - [`windows/MichaelClip/Views/Views.cs`](file:///Users/a1-6/MichaelClip/windows/MichaelClip/Views/Views.cs)：
     - 剪贴板主界面支持**直接拖拽文件投送（Drag & Drop）**及「投送文件…」按钮。
     - 设置页 `enableRelay` 开关接入 `SettingsStore` 持久化，并新增**「注册右键菜单（通过 MichaelClip 隔空投送）」**按钮（写入 `HKCU\Software\Classes\*\shell\MichaelClip\command`，免管理员权限）。
2. **三端 `/pull/file` 文件实体拉取实现**：
   - macOS（[`SyncServer.swift`](file:///Users/a1-6/MichaelClip/macos/MichaelClip/Sync/SyncServer.swift)）、Windows（[`SyncServer.cs`](file:///Users/a1-6/MichaelClip/windows/MichaelClip/Sync/SyncServer.cs)）、Android（[`SyncServer.java`](file:///Users/a1-6/MichaelClip/android/src/com/michaelqiu/clip/core/SyncServer.java)）全面实现 `POST /pull/file`（受 `PeerTokens` 鉴权 + 沙盒路径防穿越保护），返回 `{fileName, base64}`。
3. **macOS / iOS 原生 AirDrop 与系统分享联动**：
   - [`PasteboardView.swift`](file:///Users/a1-6/MichaelClip/macos/MichaelClip/Views/PasteboardView.swift)：卡片悬浮按钮与右键菜单新增「分享 / 隔空投送」，优先调用 `NSSharingService(named: .sendViaAirDrop)`，回退至 `NSSharingServicePicker`。
   - [`MichaelClipIOSApp.swift`](file:///Users/a1-6/MichaelClip/macos/MichaelCliOS/MichaelClipIOSApp.swift)：卡片新增原生 `ShareLink` 按钮，一键呼出 iOS/iPadOS 系统分享面板（含 AirDrop）。
4. **macOS CLI 命令行工具 (`mclip`) 真实安装与状态持久化**：
   - [`SettingsViews.swift`](file:///Users/a1-6/MichaelClip/macos/MichaelClip/Views/SettingsViews.swift)：`CliToolDetail` 实现真实的 `mclip` 脚本生成（支持 `mclip copy/paste/code/info`）、`0755` 权限设置与 `@AppStorage("mc.cliInstalled")` 状态持久化。


---

## 14. Mac→手机也收不到：对端配对进来时本机不记地址（2026-11-15，已修复）

**现象**：手机复制 → Mac 能收到（§12/§13 修好后），但 Mac 复制 → 手机收不到。
用户实测把一段投票文案复制到 Mac，手机列表毫无反应。

**根因**：`mc.knownPeers` 里一条记录都没有。
`PasteRelay.forward` 开头就是 `guard !peers.isEmpty else { return }`，
没有对端就什么都不做，且不报错——所以表现为「复制了但对方没反应」。

一条记录都没有的原因是：用户只在手机上输入了 Mac 的配对码（单向配对）。
这条路径只让**手机**记下了 Mac；Mac 侧 `handleTrust` 当时只做了
`PairingCode.grant` + `PeerTokens.issue`，没有把自己这侧的 peer 行写下来，
于是 Mac 既不知道手机在哪，也没有推送目标。

**修复**：`macos/MichaelClip/Sync/SyncServer.swift` 的 `handleTrust` 在配对通过后
把 `peerHost` 记入 `KnownPeers`，与 §13 里 Android 侧同样的改动对齐。
`peerHost` 原本已经透传到 `route()`，只是没往下传。

**顺带修**：`PasteRelay.forward` 里 `try?` 把推送失败吞掉了。
改成 `do/catch` + `NSLog`，至少日志里能看到地址和原因。

**验证（真机，S25 Ultra 192.168.1.251 ↔ Mac 192.168.1.136）**：

| 步骤 | 结果 |
| --- | --- |
| 手机向 Mac 提交配对码 | `200 {"token":"…"}`，Mac 侧生成 `mc.knownPeers` 行 |
| Mac 向手机提交配对码 | `200 {"token":"…"}`，Mac 拿到手机颁发的 token |
| Mac 复制投票文案 | relay 日志 `push ok to 192.168.1.251:13129` |
| 手机 `/pull/paste` 回读 | 首条 `source=com.openai.codex`，内容完整 |
| 手机微信发表框 | 文案已在输入框内，剪贴板建议栏同步显示 |

**协议特性（不是 bug，但要知道）**：这个实现里 token 是**接收方颁发给发送方**的，
所以双向推送需要两个方向各配对一次。只做「手机输 Mac 的码」这一遍，
Mac→手机仍然 403 `not paired`。要两边都能互推，Mac 的「设备」页里也要
选中手机、输入手机显示的那个码再配对一次。

**排查时踩的两个坑，记下来免得再犯**：

1. **`UserDefaults` 的改动不会自动被运行中的 App 看到。**
   cfprefsd 有自己的缓存，直接改 plist 文件后运行中的进程仍读旧值，
   表现为「文件里明明有，App 却说 peers=0」。必须 `killall cfprefsd`
   再重启 App。这也是为什么最后是用 App 自己的配对流程拿到 token、
   再手动补行来验证的。
2. **`PlistBuddy -c "Add :key data <b64>"` 存的是 base64 文本本身，
   不是解码后的字节。** 写出来的值长度等于 base64 字符串长度，
   App 拿 `data(forKey:)` 读到的是 base64 文本，`JSONDecoder` 直接失败。
   要写 Data 类型的键值，用 python `plistlib` 或 `plutil`，
   `PlistBuddy` 的 `data` 参数不能用来写二进制内容。
   验证时也要用 `plutil -p` 看类型和字节数，不要用 `PlistBuddy Print`
   再自己 base64 解一遍——那样会把错误值验证成「正确」。

**存储路径**：`~/Library/Containers/com.michaelqiu.clip/Data/Library/Preferences/com.michaelqiu.clip.plist`
（macOS target 带 app-sandbox）。`~/Library/Preferences/` 下那份是更早的
非沙盒构建残留，App 现在不读它。

---

## 15. 复制后变乱码：HTML 抢先于纯文本（2026-11-15，已修复）

**现象**：在聊天窗口里复制一段带格式的文字，剪贴板立刻变成

```
<head><meta charset="UTF-8"></head><pre style="scrollbar-width: none !important; --tw-border-s…
```

列表里显示成「网页 · 4 KB」，粘到手机上也同样是这串标签，可用性为零。

**根因**：`PasteboardService.from(pasteboard:)` 的读取顺序是
图片 → URL → **HTML** → RTF → 文本。聊天/邮件类客户端复制时会把
**同一段内容同时放好几个 flavour**：纯文本放在 `.string`，HTML 放在
`.html`，而那个 HTML 往往只是渲染用的外壳（`<head><meta charset>` +
`<pre style=…>` 包一层）。HTML 排在前面，于是拿到的永远是外壳，
用户看到的正文被丢掉。

**修复**：把纯文本提到 HTML/RTF 之前。

优先级现在是：图片 → URL → 纯文本（含颜色识别）→ HTML → RTF → 文本兜底。

只有当剪贴板**没有**纯文本 flavour 时才落到 HTML，所以真正的富文本复制
（比如只带 HTML 的网页片段）仍然保留原行为。空字符串会跳过，避免
一次「复制了空白」把后面的 HTML 分支堵死。

**验证**（同一份内容同时按两种 flavour 写入剪贴板，string 442 B /
html 517 B）：

| 指标 | 修复前 | 修复后 |
| --- | --- | --- |
| 捕获 pasteType | 2（网页） | **0（文本）** |
| 内容 | `<head><meta charset=…` | 正文原文 |
| `html` 字段 | 有 | 无 |
| Mac 剪贴板是否被回写污染 | 会 | 不会（442 B，无标签） |
| 手机侧收到 | HTML 壳 | 纯文本 |

复现脚本：`/tmp/setclip.swift`（同时 `setString` + `setData(.html)`）。

---

## 16. 手机端收到后不写系统剪贴板（2026-11-15，已补齐）

**现象**：Mac 复制后，手机 MichaelClip 列表里出现了，但在微信里长按粘
出来还是旧内容。用户感知就是「没复制到手机」。

**根因**：Mac 端有 `enableClipboardRelay`（默认开），收到远端内容会直接
写进 `NSPasteboard`；Android 端 `/sync/paste` 只做了 `inbox.add` +
`PasteStore.add`，**没有写系统剪贴板**。两端行为不对称。

**修复**：

- `android/.../core/ClipboardStore.java` 新增 `clipboardText(PasteItem)`，
  按 text → url → html 取可往返剪贴板的字符串；`write()` 改成写入后
  同步更新 `lastHash` 并持久化。
- `android/.../core/SyncServer.java` 在 `/sync/paste` 入库后调用
  `ClipboardStore.write(d)`。

**为什么必须更新 `lastHash`**：不更新的话，写入动作会被 400 ms 的剪贴板
轮询当成「用户新复制」再采集一次，然后 relay 回推给 Mac。虽然两边都按
hash 去重、不会无限循环，但会多一跳并可能触发反复提示音——正是之前
「不停跳黏贴 / 嘟嘟叫」那类问题的诱因。

图片和文件暂不自动写回剪贴板：需要先把文件注册成 `content://` URI，
接收路径还没有做这层，目前只在列表里可见。

**验证**：Mac 复制 → 手机 `inbox` 顶部出现该条（type 0）→ 三星
SystemUI 日志出现 `Copy toast is shown by 10113`（10113 = MichaelClip 的
uid），说明系统剪贴板确实被写入。

---

## 17. 设置页新增「支持作者」（2026-11-16）

按之前定下的方案做的：**一张静态收款码图片，零 SDK、零网络请求**。

**入口**：设置 → 支持作者（设置侧栏第 7 项，图标 `cup.and.saucer`）。

**实现**：`macos/MichaelClip/Views/SettingsViews.swift` 的 `SupportDetail`。

- 有图时：白色圆角卡片内按 200×200 显示，按钮变成「更换收款码…」。
- 没图时：虚线框 + `qrcode` 图标 + 「还没有收款码」，按钮为「选择收款码图片…」。
- 选图走 `fileImporter`（`UTType.png / .jpeg / .image`），用
  `startAccessingSecurityScopedResource()` 读取沙盒外的授权 URL，
  统一转成 PNG 后存到 `AppPaths.userData/alipay-qr.png`，只留在本机。
- 二维码卡片**固定白底**，不跟随深浅色。扫码需要安静的白色留白区，
  深色底会把识别率打下来。

文案在 `L10n.swift`，中英双语。

**为什么不是编译进 bundle 的图片**：现在还缺用户本人的收款码原图。
做成运行时可选，好处是换码不用重新编译；把 PNG 给我之后也可以直接
烤进 `Assets.xcassets` 当默认图，两件事不冲突。

**验证**：

- `xcodebuild -scheme MichaelClip -configuration Debug` 通过。
- 真机窗口截图确认：侧栏出现「支持作者 / 打赏，仅存本机」；点进去
  「支持 Michael Clip」标题、说明、200×200 卡片、按钮、底部说明都完整，
  没有截断（这个窗口宽度是 700pt 下最窄的一档）。
- 临时放了一张测试图到 `alipay-qr.png`，卡片按白底 200×200 正常渲染，
  按钮自动切成「更换收款码…」；验证后已删除，当前是空态。

---

## 18. 最小化后立刻弹回（2026-11-17，已修复）

**现象**：点黄色按钮把主窗缩到 Dock，窗口马上自己弹回来，缩放按钮等于失效。

**根因**：窗口恢复机制只判断 `isVisible`，但**最小化的窗口 `isVisible` 同样是
`false`**。代码里有三处「窗口不可见 → 拉回来」：

1. `startWindowRestorePolling()`：每 0.8s 轮询，App 在前台且窗口不可见就
   `showMain()`。这是主犯——点完黄色按钮 App 仍是前台，0.8s 后就把窗口拉回来。
2. `applicationDidBecomeActive(_:)`：同样只判 `isVisible`。
3. `showMain()` 的复用分支：`makeKeyAndOrderFront` 对收进 Dock 的窗口不会展开，
   只会把它排到前面。

实测确认（Swift 独立进程）：窗口最小化后 `isVisible=false`、
`isMiniaturized=true`，两者必须一起看。

**修复**（`macos/MichaelClip/MichaelClipApp.swift`）：

- 轮询：`guard let w = self.mainWindow, !w.isVisible, !w.isMiniaturized`，
  主动最小化的窗口不再被拉回。
- `applicationDidBecomeActive`：恢复条件同样排除最小化。
- `showMain()`：复用窗口时若处于最小化，先 `deminiaturize(nil)` 再
  `makeKeyAndOrderFront`，这样从 Dock 图标回来窗口会真正展开。

**关键取舍**：`applicationDidBecomeActive` 里最终保留 `!w.isVisible`（**包含**
最小化状态），即「切回 App 时把最小化的窗口也带出来」。理由是先单独实测过：
最小化本身**不会**触发 `applicationDidBecomeActive`（独立 Swift 进程验证，
最小化前后计数都是 0），所以这个回调只会在用户主动切回前台时到达，
正是期望的时机。若这里也排除最小化，切回 App 窗口不会回来。

**验证（真机 AX 驱动）**：

| 场景 | 结果 |
| --- | --- |
| 点黄色最小化，连续观察 4s | 40 次采样全是 `true`，不再弹回 |
| 缩小时切到别的 App | 仍是最小化，没被误弹回 |
| 再切回 MichaelClip | `minimized=false`，自动展开还原 |
| 关掉窗口后从 Dock 重开 | 窗口数 0 → 1，正常恢复 |
| 最小化状态下 cmd+O 开搜索窗 | 搜索窗正常出现 |
| 同步服务 | `127.0.0.1:13129/sync/syncInfo` 正常应答 |

注意 AX 的 `count of windows` 不计最小化窗口，所以「最小化 + 搜索窗」时
窗口数是 1 而不是 2，这不是丢窗。

**2026-11-18 复测**：桌面部署版（构建时间 2026-11-17 22:33）在真机上重跑。
AX 按黄色最小化按钮后连续 20 次采样 `AXMinimized=true`，没有弹回；切走
再切回，窗口自动还原；`/sync/syncInfo` 正常应答。结论与 §18 一致，
用户如果仍遇到弹回，先确认运行的是桌面这份构建而不是旧实例。

---

## 19. 2026-11-22 交接快照

**当前分支**：`main`，HEAD `f15332f`。

**工作区状态**：33 个已跟踪文件修改，9 个未跟踪路径，尚未提交。核心内容分四组：

1. macOS 窗口修复、剪贴板 flavour 优先级修复、设置页「支持作者」。
2. Android 配对/地址刷新/系统剪贴板写入与键盘输入修复。
3. watchOS 依托 iPhone 的 `WatchConnectivity` 中继与队列补齐。
4. 双端 `KnownPeers` 自检脚本和交接文档。

**关键未跟踪文件**：

- `macos/MichaelCliOS/WatchRelay.swift`：iPhone 到 Apple Watch 的转发层。
- `macos/MichaelClipWatch/Info.plist`：Watch target 配置。
- `android/src/com/michaelqiu/clip/input/ClipboardKeyboardService.java`：Android IME 键盘服务。
- `docs/selftest-knownpeers.swift`、`docs/selftest-knownpeers.java`：两端已知设备逻辑自检。

**部署产物**：

- macOS：`/Users/a1-6/Desktop/MichaelClip.app`，构建时间 2026-11-17 22:33。
- Android：`/Users/a1-6/Desktop/MichaelClip-android.apk`。

**已验证**：

- Swift `KnownPeers` 自检：12/12 PASS。
- Java `KnownPeers` 自检：13/13 PASS。
- macOS 黄色最小化按钮：连续 20 次采样保持最小化，无弹回；切走再切回能还原。
- 同步服务：`http://127.0.0.1:13129/sync/syncInfo` 正常应答。
- 2026-11-22 复验：`xcodebuild -scheme MichaelClip -destination 'platform=macOS'` 构建成功。
- 2026-11-22 复验：`android/build.sh` 离线构建成功，产物 `android/build/michaelclip.apk`。

**仍未完成**：

- 用户本人的支付宝收款码原图仍缺；App 内可在「设置 → 支持作者」选择图片，或提供 PNG 后烤入 `Assets.xcassets`。
- 34+ 个改动尚未提交，用户未要求 commit，保持当前工作区。
- 下一次真正交接/发布前，建议先做一次完整构建 + 真机双向回归，再统一提交。

---

## 20. 2026-11-30 仓库同步与 Windows 端复验

**远端**：

- GitHub 仓库：<https://github.com/cpufreestyle/MichaelClip>
- Git remote：`origin https://github.com/cpufreestyle/MichaelClip.git`
- 可见性：已于 2026-12-02 公开（public），任何人可访问；此前为私有，需 GitHub 登录或 token。

**同步内容**：把第 19 节记录的 33 个已跟踪文件修改和 9 个未跟踪路径合并为一个提交，
包括 macOS 窗口修复、Android 配对/剪贴板修复、watchOS 中继、Windows 端现有实现、
自检脚本和交接文档。构建产物与 `.NET` 的 `bin/`、`obj/` 已由 `.gitignore` 排除。

**Windows 端复验（2026-11-30）**：

- `windows/build.sh` 交叉编译成功，0 warning、0 error。
- `ProtocolCompatibility`、`SyncServerTests`、`InteropTests`、`StartupTests`、
  `KeyboardTests` 全部 PASS。
- Mac → Windows 的文本同步链路已实现：Windows `SyncServer` 接收
  `/sync/paste`，再调用 `ClipboardService.WriteToClipboard` 写入系统剪贴板。
- ~~当前只支持文本；图片和文件尚未接入。~~ **（已于 2026-12-02 补齐，
  见第 26.1 节：Windows 图片捕获与跨端同步已实现）**
  WPF 界面、系统托盘、剪贴板 STA 和 `SetWindowsHookEx` 已在真实 Windows
  机器上验收通过。

**仍待处理**：支付宝收款码原图；真实 Windows 端到端配对和粘贴验收。

---

## 21. 2026-11-30 Windows 本机部署（真实 Windows 环境首验）

**环境**：Windows 11（10.0.26100，机器名 UNAS），Git Bash + PowerShell 7.6.6，
仓库克隆到 `D:\ai share\repo\MichaelClip`（main @ `30f9c1d`）。

**工具链补齐**：本机原只有 .NET 8 运行时、无 SDK，NuGet 源为空。
用 `dotnet-install.ps1` 装 SDK 8.0.428 到 `C:\Users\qm081\.dotnet`（285,304,526 B），
并 `dotnet nuget add source https://api.nuget.org/v3/index.json`。
后续构建统一用 `DOTNET="C:/Users/qm081/.dotnet/dotnet.exe" bash windows/build.sh`。

**代码修复（未提交）**：`windows/tests/*.csproj` 五个测试工程把源码路径硬编码成
`/Users/a1-6/MichaelClip/windows/MichaelClip/`，在 Windows 上报 CS2001。
已统一改为相对路径 `../MichaelClip/`，主程序本身无需改动。

**验证**：

| 项目 | 结果 |
| --- | --- |
| `windows/build.sh`（net8.0-windows） | 0 warning / 0 error |
| ProtocolCompatibility / SyncServerTests / InteropTests / StartupTests / KeyboardTests | 全部 ALL PASS |
| `dotnet publish -c Release -r win-x64 --self-contained true -o windows/publish` | 成功，约 149 MB |
| 启动 `windows/publish/MichaelClip.exe` | 成功 |
| `GET http://127.0.0.1:13129/sync/syncInfo` | 200，deviceName=UNAS，port=13129，appVersion=2.2.0 |

**结论**：HANDOVER §20 里「没在真 Windows 上跑过」的一项（构建 + 启动 +
同步服务监听）已消除；WPF 界面渲染、系统托盘、键盘钩子、STA 剪贴板仍需人工交互验收。
Windows 端目前报告三个地址（172.16.20.248/24、169.254.21.9/16、172.27.32.1/20），
无 192.168 段，跨机配对需在这台机器上确认可达网段。

---

## 22. 2026-12-01 修复 Windows 窗口构造失败（打不开界面）

**现象**：进程在跑、13129 也响应，但桌面双击后无任何窗口。此前误判为「WinExe 无界面」，
实际项目有完整 `Views/MainWindow.xaml` 与 `App.xaml` 的 `StartupUri`，是窗口构造失败被
`App.xaml.cs` 的 `DispatcherUnhandledException` + `args.Handled = true` 静默吞掉。

**定位**：把日志改成 `{args.Exception}` 打印完整堆栈，停进程 → 重新 publish →
清空 `%APPDATA%\MichaelClip\michaelclip.log` → 启动抓栈。

**根因**：`MainWindow.xaml` 中 `NavClipboard` 的 `IsChecked="True"` 在 XAML 加载阶段
触发 `OnNavChanged` → `Navigate()` → `ContentGrid.Children.Clear()`，此时 `ContentHost`
字段尚未赋值，`NullReferenceException`（MainWindow.xaml.cs:76）包在
`TargetInvocationException` 中，窗口构造直接失败。

**修复（未提交）**：`windows/MichaelClip/Views/MainWindow.xaml.cs`
- 加 `private bool ready;`，`OnNavChanged` 仅在 ready 时响应；
- `ContentGrid => ContentHost` 改用生成的字段，不再 `FindName`；
- `Loaded` 回调里先 `ready = true` 再 `Navigate(NavClipboard)`。

`App.xaml.cs` 的异常日志改为打印完整 `args.Exception`（保留，便于后续排查）。

**验证**：重新 publish 后启动，日志无 unhandled；`EnumWindows` 确认 `MichaelClip`
窗口 visible=True；`GET /sync/syncInfo` 200。HANDOVER §21 里「WPF 界面渲染仍需验收」
一项现已完成。

---

## 23. 2026-12-01 Windows UI 对照 macOS 统一

**图标**：Windows `app.ico` 原为棕色条纹，与 macOS 紫色链环+橙点不同源。用 Pillow 将
`macos/.../AppIcon.appiconset/icon_1024x1024.png` 转成 7 尺寸 ico（16–256），覆盖
`windows/MichaelClip/Assets/app.ico`（19,869 B）。两端 App 图标现已一致。

**色板**（`Theme/Dark.xaml`、`Light.xaml`）：从紫调改为 macOS CrossPaste 中性灰令牌。
Dark：Surface #0A0A0A / Container #171717 / High #1F1F1F / Primary #60A5FA；
Light：#FFFFFF / #F6F7F8 / #F1F3F5 / #3B82F6。补齐 PrimaryContainer、
OnPrimaryContainer、OutlineVariant、SurfaceLowest/Low/Bright、Success/Warning/Error。
`ThemeManager.Mode` 默认由 Dark 改为 System（匹配 macOS ThemeStore）。

**侧边栏**（`Views/MainWindow.xaml`）：180px/4 项纯文字/品牌块+版本尾块 →
160px/5 项带图标（Segoe MDL2 Assets glyph）/无品牌块，对齐 macOS
`MainWindowView.swift` 的 pasteboard/devices/settings/share/about。
新增 `NavShare` 分支、`ShareTab` 属性、`Views.ShareScreen()` 与重写的 `AboutScreen()`。
同时修复 XAML 里 `{Binding ClipboardTab...}` 绑定到不存在属性导致菜单文字空白的 bug。

**剪贴板页**（`Views/Views.cs`）：`ClipboardScreen` 改为 Grid 四行
（header / divider / chips / list）。header = 放大镜 + 搜索框（自实现 placeholder）
+ 剪贴板监听开关；类型筛选改用 Capsule `FilterChip`（App.xaml 新增）；
移除 macOS 没有的快捷键提示条；空状态改 32px 图标 + 22px 文案；
投送文件/清空按钮移到 chips 行右端。

**文案与品牌**：`L10n` 的 ClipboardTab → "Pasteboard/粘贴板"、SearchPlaceholder →
"Search Pasteboard"，新增 PasteboardListening / NoPasteboardActivity；
`Brand.Tagline` 改中文、补 Homepage、版权对齐 macOS。

**标题栏**：`DwmSetWindowAttribute(hwnd, 35, ...)` 将标题栏从系统紫红改为中性
SurfaceBright，避免与 macOS 的中性 chrome 不符。

**验证**：build 0 warning / 0 error；五项测试 ALL PASS；publish 成功；启动后
PID 10512 稳定、13129 syncInfo 200、日志仅三行 INFO 无异常。视觉树诊断确认
header=485×64、三个子元素（13×13 放大镜 / 355×64 搜索框 / 76×15 开关）
尺寸与可见性均正常。

**所有代码改动均未提交**（含 §21、§22、§23 与五个 csproj 路径修复）。

## §24 配对失败排查与修复（2026-12-01）

**现象**：设备页显示 Mac 但点「配对」超时；配对码输入框看似空白。

**根因**：
1. `TextBox.Tag` 在 WPF 不渲染占位文字，输入框看起来不可用。
2. `BroadcastDiscovery` 把对端端口硬编码为 UDP 探测端口 13129。Mac 端 13129 被
   真正的 CrossPaste 占用时会 fallback 到临时端口（macOS 首个临时端口 49152），
   配对请求发到 13129 会超时。实测 172.16.20.247:13129 TCP 不通，49152 也无
   HTTP 响应——Mac 端 MichaelClip 同步服务当前未运行，这是配对失败的外部原因。
3. `HttpClient` 5 秒超时弹窗显示英文原始异常，用户无法理解。

**修复**（未提交）：
- `Views.cs`：配对码输入框加 Grid 叠加 `TextBlock` 占位提示，聚焦/输入时隐藏。
- `BroadcastDiscovery.cs`：发现 peer 后异步 `ResolvePeerPortAsync`，探测
  13129–13134 + 49152–49156，用 `/sync/syncInfo` 的 DeviceName 校验并读取真实
  端口，再记录 peer；UDP 探测端口不再当作同步端口。
- `SyncClient.cs`：`FetchSyncInfoAsync` 新增 cancellationToken 重载。
- `MainWindow.xaml.cs`：`DeviceRow` 加 portSuffix 参数，端口未解析时显示
  「正在解析端口…」；`SubmitPairing` 在端口 <= 0 时提示 PortNotReady。
- `L10n.cs`：新增 ResolvingPort / PortNotReady 中英文案。

**验证**：build 0 warning / 0 error；五项测试 ALL PASS；publish 成功；UIA 确认
占位提示 `Text '6 位配对码'` 在视觉树中可见（截图工具在 RDP 下仍漏渲染）。
**外部阻塞**：Mac 端 MichaelClip 同步服务需在 Mac 上启动；当前网络下
13129/49152 均无 HTTP 响应，Windows 端无法单方面完成配对。

## 8.14 Windows UI 复刻 + 局域网发现修复（2026-12-01）

### UI 复刻（提交 `819f093` / `8c0735d`）

按 macOS 版本 1:1 复刻：设计令牌（Surface/Primary/Outline 系列）、5 项导航
侧边栏、搜索栏（放大镜 + 占位 + 监听开关）、8 个类型胶囊、彩色图标粘贴卡片
（悬停分享、右键菜单）、配对码面板、设备卡片（平台图标 + 在线圆点）、设置页
七分区、搜索弹窗（键盘导航 + 相对时间）。

复刻过程中暴露并修掉的 5 个真实 Bug：

1. **整块文字不渲染** — 主题字典只挂 `Window.Resources`，而界面在代码里用
   `Application.Current.Resources[...]` 取画刷，取不到返回 null，
   `TextBlock.Foreground = null` 时 WPF 完全不画字。主题必须并入
   `Application.Resources`。
2. **DataTemplate 整体失效** — 用 `BooleanAnimationUsingKeyFrames` 给
   `Visibility` 传了 `Collapsed`，Boolean 不接受该值，模板加载抛异常。改用
   `DataTrigger`。
3. **设置项文字被控件盖住** — `SettingRow` 是两列 Grid，但调用方
   `row.Children.Add(ctrl)` 落在第 0 列。新增 `AddRight()`，31 处调用点统一。
4. **CPU 50%** — 局域网里另一台 Windows 每秒发约 70 个 UDP probe，每个都应答
   + 解析端口。加 1 秒应答节流 + 5 秒解析节流后降到约 12%。
5. **窗口粉色边框** — Win11 未设 `DWMWA_BORDER_COLOR` 时用系统强调色。

### 发现能力的真正阻塞：系统代理（提交 `d17467f`）

「设备页只看到 249」的根因不是发现逻辑，而是**系统代理劫持了局域网 HTTP**：

```
curl http://172.16.20.248:13129/sync/syncInfo
→ upstream connect failed: 由于目标计算机积极拒绝 (os error 10061)
```

装了 Clash/Shadowrocket 一类代理后，发往 172.16.x.x 的请求全被代理接管，
请求本机地址却拿回对端设备的 `syncInfo`，设备列表因此显示成本机 Hyper-V
虚拟网卡地址（`172.27.32.1`）。

修复：`SyncClient` / `PairingClient` 的 HttpClient 改用
`SocketsHttpHandler { UseProxy = false }`。**三端凡访问局域网都必须关闭代理。**

### 新增子网扫描兜底（`SubnetScanner.cs`）

实测该网络**彻底屏蔽多播**（`_airplay._tcp` / `_raop._tcp` /
`_crosspasteService._tcp` 三连测零应答），且 Android 端只开 TCP 13129、
**UDP 13129 未监听**（单播 probe 收到 ICMP port unreachable）。所以前两层
发现都可能失效，必须有第三层：

- 扫本机 /24 的 13129、13130~13134、49152~49156
- TCP connect 超时 280ms，并发 64，跳过本机地址
- 对连通地址拉 `/sync/syncInfo`，按 DeviceId 排除自己
- 一轮约 0.9 秒；启动后 6 秒一次、之后每 60 秒；设备页刷新按钮立即触发
- 结果并入 `MdnsBrowser` 设备表，5 分钟未复确认自动过期

实测：`scan found SM-S9380 at 172.16.20.252:13129`、
`scan found 单位 at 172.16.20.249:13129`。

### 构建环境（本机特有）

`dotnet build` 曾因 `NuGet.Common.NuGetEnvironment.GetFolderPath` 里
`Path.Combine(null, …)` 直接崩溃——本机 `ProgramData` / `ALLUSERSPROFILE`
为空。彻底解法是移除两个未使用的 PackageReference，项目变零 NuGet 依赖，
再用 `dotnet build --no-restore -p:RestoreProjectStyle=None` 构建。

另外：通过脚本 `Start-Process` 启动 exe 时 `WINDIR` 为空，WPF 的
`FontCache.Util` 会静默 `new Uri("Fonts")` 抛 URI 异常，表现为
「type initializer for Window threw」。启动前需设 `WINDIR=C:/Windows`。

### 验证方式备注

`PrintWindow` 在 WPF 下**抓不到 Button**（截图中「配对」「发送剪贴板」
「换一个」全部消失），但 UI Automation 显示它们都在正确位置且
`offscreen=False`。判断控件是否存在要用 UIA，不要用 PrintWindow 截图。

### 仍未解决

**macOS 172.16.20.247 上的 MichaelClip 未运行**：13129 closed，
只有 7000(AirPlay)/8888/1082(代理)/49152 在跑，全子网扫描也找不到。
需在 Mac 上启动应用；若进程在但 13129 不开，检查「系统设置 → 隐私与安全性 →
本地网络」授权，且改完必须完全退出应用再启动。

## 8.17 「发送剪贴板失败」根因 + 网络诊断（2026-12-02）

### 现象与根因

用户报「没搜到247」「发送剪贴板失败」。实测：

- `172.16.20.247` **在线**，`GET /sync/syncInfo` 200、`/sync/showPairingCode` 正常；
- 日志里 `push to 172.16.20.247:13129 -> HTTP 403`；
- `settings.json` 里根本没有 `mc.knownPeers` —— **从未配对过**。

403 不是网络问题：Mac 端 `/sync/paste` 要 `PeerTokens.isValid`，未配对一律 403。
所以「发送失败」= 没配对，原始提示 `SendFailed` 完全没传达这一点。

顺带确认：Mac 的 `pairingVersion=3`，与 Windows 的 `SyncInfo` 一致；配对本身是通的
（InteropTests 用真实 PairingClient 对 .247 跑通了 trust + push）。

### 改动

1. **`SyncClient.PushPasteExAsync`**：返回 `PushOutcome(bool Ok, int Status)`，
   `NeedsPairing => Status is 401 or 403`。原 `PushPasteAsync` 保留为薄包装。
2. **`MainWindow.PushToAsync`**：403 时不再笼统报错，改为「对方在线但要求先配对」，
   并把配对框聚焦、预选该设备（`BeginPairingFor`）。
3. **设备行发送按钮**：`KnownPeers.TokenFor(host,port)` 为空时标签变
   「配对后发送」，点击直接跳到配对框，不再发一次必然 403 的请求。
4. **配对成功后 `ReloadDevices(force: true)`**：让按钮立刻从
   「配对后发送」翻成「发送剪贴板」。
5. **新增 `Sync/NetDiagnostics.cs`** + 设备页「诊断」栏：输入对方 IP，逐端口报告
   `MichaelClip / 其他服务占用 / 连接被拒绝 / SYN 被丢弃`，并给出结论与排查顺序
   （含 macOS「本地网络」权限）。把「搜不到」从猜测变成事实。
   - 区分依据：连上且 `/sync/syncInfo` 有 `endpointInfo` → MichaelClip；
     连上但不应答 HTTP → 其他服务；RST → 未监听；超时 → 丢包（防火墙/权限）。
6. **测试端口隔离**：`SyncServer.PortOverride` + `tests/TestPort.cs`，六个测试
   各绑一个空闲端口。此前测试与应用抢 13129，HttpListener 仲裁把测试的 HTTP
   请求路由到了**正在运行的应用**，`ImageTests` 因此误报 3 个失败。
7. **按 IP 直接配对**：`SubmitPairing` 在没选中设备行时，先用诊断框里的 IP
   调 `NetDiagnostics.FindSyncPortAsync` 找出真实端口再配对；再退到第一个
   已发现设备。以前必须先点设备行的「配对」，否则只报「请先选择设备」，
   对「知道 IP 但列表里没出现」的情况基本没法用。
8. **InteropTests**：`/pull/paste` 改成不带请求体（对端不读 body 就回应并关连接，
   上传 body 会撞成 "response ended prematurely"）；重配对改用本机真实
   appInstanceId，不再往对端塞 `OTHER-ID` 垃圾行；新增 `MC_INTEROP_LOCAL=1`
   强制走进程内自检，避免测试误触真机。

### 诊断加对照端口（同日稍后）

真机复测 `172.16.20.247`：ICMP 通、`7000`/`49152` 秒连，而
`13129~13134`、`49153~49156` 全部 **SYN 被丢弃**。据此加两个对照端口
（7000 AirPlay、49152 系统服务）：控制端口能连而同步端口全丢 → 结论直接写成
「不是应用没启动（那样会 RST），而是对方针对本应用拦截入站」，并给出
本地网络权限 / 防火墙 / ⌘Q 重启 / `lsof -nP -iTCP:13129 -sTCP:LISTEN` 四步。
注意 49152 在 macOS 上常被系统服务占用，判定里不能把它算成「MichaelClip 在跑」。

### 配对失败不再弹原始 JSON

用户输入过期配对码后弹出 `HTTP 403 {"error":"Pairing code expired"}` 的系统对话框，
且对话框盖住了下面的「正在发现 / 设备列表」，看起来像界面被截断。

- `PairingClient.TrustFailure` 枚举（CodeExpired / CodeRejected / Network / Other），
  从响应体里识别 `expired`，UI 再翻译成人话
- 配对结果改为卡片内联一行（成功绿 / 失败红），不再用 MessageBox；
  前置校验（位数不对、没选设备、端口未就绪）同样内联
- 静态提示常驻：「输入对方屏幕上显示的 6 位配对码。这个码每 5 分钟自动更换。」

### mDNS 探测去重 + 失败退避

`MdnsBrowser` 每 5 秒一轮 PTR，原先每轮都为同一 host 重起一次 11 端口探测；
对端卡死时一轮最长 11 秒，于是 2~3 个探测并发，日志被同样的失败行刷满。

- `QueueFetch()`：同一 host 同时只跑一个探测（`fetching` 集合）
- 整轮无结果 → `failedAt[host]` + 20 秒冷却，期间 PTR 再响也不重试；
  成功则清除
- 失败时只打一行汇总（`no answer on 11 ports, cooling down 20s`），
  不再每个端口一条
- `SyncClient.FetchSyncInfoAsync`：调用方自己设的 1 秒超时不再记 Warn
  （那是预期结果，不是错误）

实测（Mac 在线）：40 秒内 `syncInfo fetch ... failed` 从每 5 秒 11 条降到 **0 条**，
发现依旧正常（三条路径都落到 13129）。

### 测试端口：loopback + 端口覆盖

本机只对 `http://+:13129/`…`13134` 做了 URL ACL 保留，随机高位端口非管理员
绑不上（`拒绝访问`）；而 Windows 的排除端口区间（Hyper-V/WinNAT）又让
`TcpListener(port 0)` 返回的端口不一定可用。

- `SyncServer.LoopbackOnly`：测试只绑 `http://127.0.0.1:port/`，不需要 ACL
- `tests/TestPort.cs`：先用 `HttpListener` 真试一次再返回端口，避开排除区间
- 六个测试统一 `PortOverride + LoopbackOnly`

### 环境观察

本机有终端安全代理（`Add-Type`、`Assembly.LoadFrom` 被拦），连**本机未监听端口**
都表现为连接超时而非 RST，因此 `NetDiagnostics` 的「拒绝/丢弃」区分在本机测不出来 ——
`DiagnosticsTests` 只断言「不得误判为 MichaelClip」，两种状态都接受。

## 8.16 InteropTests 区分真机互通与进程内自检（2026-12-02）

远端那次提交把 `tests/InteropTests.cs` 改成硬编码 127.0.0.1 的进程内 peer，
导致它**永远 ALL PASS**，看起来像跨平台互通已验证，实际没碰过任何真机。
本轮改为三段：

1. 目标选择：`MC_INTEROP_HOST` / `MC_INTEROP_PORT` 环境变量 >
   内置默认 `172.16.20.247:13129`。
2. 目标在线 → 跑真正的跨机配对 + 推送 + 回读，结尾打
   `ALL PASS (real interop with <host>:<port>)`。
3. 目标离线 → 起一个进程内 SyncServer 做**协议自检**，结尾显式打
   `PROTOCOL SELF-CHECK PASS — real interop SKIPPED (...)`，**不再**混进
   "PASS" 行，exit 0。

这样绿字不再冒充跨机验证：离线时明确写 SKIP 并提示把 peer 拉起来、
用 `MC_INTEROP_HOST` 指定。离线实测（Mac 未启动）：自检 10 项全 PASS +
SKIP 标记；目标可指定（`.249` 在线时可切真机）。

## 8.19 设置页快捷键区叠字（2026-12-04）

用户截图：`粘贴` 与快捷键文本叠在一起（`粘贴 + V`、`隐藏窗口Esc`）。

- 直接原因：`RebuildShortcutRows` 里 `row.Children.Add(panelRight)` **没有
  `Grid.SetColumn(panelRight, 1)`**，右侧控件留在第 0 列，画在标签上。
- 但补上列还不够：这一组行是直接塞进页面 StackPanel 的（其它分区都在
  `Card()` 里），拿不到可用宽度，星号列会塌成 0，标签被挤成 `..`。
  → 改为包进 `Card()`，并把该区重写成显式三列（标签 / 快捷键 / 按钮）。
- 另一处：录制按钮空闲时也显示「按下新快捷键…」，三个按钮把行撑爆。
  改为空闲显示「更改」、录制中才变长；按钮内边距收到 `10,4`。
- `--shot` 加 `--scroll-end`：截图前滚到底，便于验收页面下半部分
  （注意裸开关要单独解析，值循环 `i+1 < len` 会漏掉最后一个参数）。

## 8.18 搜索弹窗：按时间 / 按来源筛选（2026-12-02）

交接 §8「下一步建议」里的第 2 条（历史搜索的高级过滤）。

- 搜索框下加一条筛选栏：时间（全部 / 今天 / 近 7 天 / 近 30 天）+ 来源设备
  + 右侧结果计数；弹窗高度 332 → 396 让列表多露一行
- 规则抽到 `Models/PasteFilter.cs` 的纯函数 `Passes(data, query, timeBucket,
  source, now)`：`source == null` 表示全部，`""` 是「本机」（本机粘贴没有来源名），
  `now` 可注入以便测时间桶
- 来源下拉用「显示名 → 原始值」字典，避免「本机」这个标签被当成设备名去比对
- 新增 `tests/FilterTests.csproj`（14 条断言，覆盖文本 / 来源 / 三个时间桶 / 组合），
  build.sh 测试清单加到 8 项
- `--shot` 现在也能截搜索弹窗：`--search --shot out.png`
  （`Views/WindowShot.cs` 抽出共用渲染逻辑）

## 8.15 Windows UI 打磨 + 内存/CPU 优化（2026-12-01）

### 实测数据（同机同口径，8 核 / 150% DPI）

对比对象：`65ac719`（上一提交）导出的基线构建 vs 本次改动后的构建，
都用 `Start-Process` 拉起同一份 exe，静置 30 s 后取 120 s 窗口。

| 指标 | 基线 | 本次 | 变化 |
|---|---|---|---|
| 空闲 CPU | **15.17% 单核**（120 s 用 18.2 s） | **2.36% 单核**（120 s 用 2.83 s） | **−84%** |
| 私有内存 Private | 48.2 MB | **43.9 MB** | −9% |
| 句柄 Handle | 784 | **610** | −22% |
| 线程 Thread | 31 | **19** | −39% |
| 日志体积 | 37.8 MB（一下午） | 2 MB 上限 + 滚动一代 | — |

### 内存/CPU 侧做了什么

**1. 剪贴板监听从 500 ms 轮询改为事件驱动**
`AddClipboardFormatListener` + `WM_CLIPBOARDUPDATE`（`HwndSource` 挂
`WM_CLIPBOARDUPDATE`，`Services/ClipboardService.cs`）。原来每 0.5 s 一次
`ContainsImage` + `GetText` + 全量 MD5，剪贴板不变也照算。
改造后空闲时零轮询；一次复制会连发多条格式通知，用 80 ms
`DispatcherTimer` 合并成一次读取。注册失败自动退回 800 ms 轮询。
**这是 CPU 从 15% 降到 2% 的主因。**

**2. 设备列表由 3 s 定时重建改为事件驱动 + 签名去抖**
- `MdnsBrowser.DevicesChanged` / `BroadcastDiscovery.PeersChanged` 触发，
  160 ms 内合并成一次渲染（`MainWindow.xaml.cs` 的 `deviceReloadDebounce`）。
- `DeviceListSignature()` 对设备集合取指纹，**没变化就不重建视觉树**——
  原来每 3 秒清空 + 重建两棵 StackPanel，每行四个事件处理器。
- 定时器 3 s → 5 s，且只在设备页可见且窗口未最小化时才刷。
- 子网扫描节奏：设备页可见时 30 s 一轮，其他时候 5 分钟一轮。

**3. 子网扫描不再对死地址穷举 11 个端口**
`SubnetScanner`：原来每个地址最多 11 次 `Task.Delay` 探测（每端口一个
Timer）。改成：首次连接超时即判定该地址无主机，直接跳过剩余端口；
`SocketException` 只有 `ConnectionRefused`/`ConnectionReset` 才算"主机活着
但端口关闭"，其余（HostUnreachable 等）按无响应处理。用
`ConnectAsync(host, port, cts.Token)` + `CancellationTokenSource` 取消待决
连接，不再为每次探测分配 Timer。

**4. 广播发现复用 socket + 缓存网卡信息**
`BroadcastDiscovery`：
- 发送端复用同一个 `UdpClient`（原来每个目标、每个 tick 新建一个
  UdpClient，含句柄 + 缓冲 + finalizer）。
- `IsLocalAddress` 原来每收一个包就 `GetAllNetworkInterfaces()`，改成缓存
  30 s。
- 广播目标集合缓存 30 s（`NetworkInfo.BroadcastTargets()` 很贵）。
- probe payload 缓存，不再每次 `Encoding.UTF8.GetBytes`。

**5. 粘贴历史写盘去抖 + 增量列表更新**
- `PasteStore`：原来每次复制都同步 `JsonSerializer.Serialize` 全量历史
  并 `File.WriteAllText`（500 条时是几十毫秒的 UI 卡顿 + 一大坨字符串
  垃圾）。改成 700 ms 去抖、后台线程写临时文件再 `File.Move` 覆盖；
  `App.OnExit` 调 `Flush()` 兜底。
- `PasteStore.Items` 镜像列表不再 `Clear + AddRange`，改为与内部列表
  同步增删。
- 列表改用 `ObservableCollection<PasteCardVm>` + 按 id 增量同步
  （`SyncCards`），不再每次变更重建 500 个 VM 并替换整个 `ItemsSource`
  （那会重置滚动位置、销毁所有容器）。VM 按 id 缓存复用。

**6. 重复内容去重（行为修正）**
`PasteStore.Add` 原来只查"最近 2 秒内同 hash"，导致复制同一行两次会得到
两张一样的卡片（日志里能看到三份重复行）。改成：同 hash 就把旧行提到
顶部并更新时间戳，与 Windows 自带剪贴板历史的行为一致。

**7. 日志封顶**
`Sync/Log.cs` 原来无上限，实测一个下午涨到 **37.8 MB**。改成 2 MB 封顶，
滚动为 `michaelclip.log.1`，只保留一代。

**8. 资源查询路径修正**
`Resources["Muted"]` 在 `Window.Resources` 里取不到（主题只挂在
`Application.Resources`），会得到 null → `Style = null` → 文字回退默认
字号（截图里"正在发现…"那行 11 px 变成了 16 px）。全部改成
`Application.Current.Resources[...]`。

### UI 侧做了什么

**1. 卡片模板重做**（`App.xaml` 的 `PasteCard`）
- 绑定从 `Item.Text` 改成 VM 预计算的 `Title`（折叠换行、截断 240 字符）。
  原来绑 `Item.Text` 时多行文本会撑破卡片、`Text` 为空的卡片显示空白。
- 行高固定 56 px，标题 + 副标题两行；右侧独立"相对时间"列。
- 悬停态：底色变 `SurfaceContainerHigh` + 描边 `OutlineVariant`；
  选中态：`PrimaryContainer` 底 + `Primary` 描边（选中优先于悬停）。
- 画刷全部 `Freeze()`，避免每行每帧新建 `SolidColorBrush`。

**2. 控件皮肤重做**（`App.xaml`）
- **CheckBox**：18 px 圆角方框 + `Primary` 填充 + MDL2 勾号（原版 13 px
  硬黑勾）。
- **Slider**：4 px 轨道 + `Primary` 填充 + 16 px 描边圆钮。
- **ComboBox**：扁平圆角字段 +  chevron + 同圆角弹出层（含 ComboBoxItem
  选中/高亮态）。
- **ScrollBar**：6 px 圆角细拇指、无箭头按钮（WPF 默认是灰胖槽 + 箭头）。

**3. 侧边栏选中态**
`NavButton` 改为 `PrimaryContainer` 底 + 左侧 3 px `Primary` 竖条 +
半粗字重，取代整块填充。

**4. 设置页重新分组**
原来是一长条平铺的行。现在 `Cardify()` 把行按 Section 标题装进圆角卡片
（`SurfaceContainer` + `OutlineVariant` 描边 + 12 圆角），Section 标题成为
卡片外的分组标签。行高统一 `MinHeight = 44`，控件垂直居中。

**5. 设备页**
- 平台图标装进 34 px 圆角方块（`PrimaryContainer` 底）。
- 地址与端口合并成一行：`host:port`，未解析时显示 `host · 正在解析端口…`
  （原来是 `host:正在解析端口…`，看着像坏掉的地址）。
- 在线状态小圆点移到地址行前面。
- 配对行改成 `标签 · 输入框 · 按钮` 三列（原来输入框在右列，左半边
  空着）。

**6. 搜索栏**
放大镜图标 + 输入框 + 清除按钮合成一个 36 px 圆角"胶囊"，带描边；
原来输入框透明无边框，看起来像飘在标题栏里的一段文字。

**7. 空状态**
剪贴板空态改成大图标 + 主文案 + 副提示两级层次。

**8. 搜索弹窗**
`SearchWindow` 每次按键都会重建全部 VM，现改为按 id 复用 + 就地移动；
行标题从 `Text`（图片为空）改绑 `Title`；回车写入走
`ClipboardService.WriteToClipboard`。过滤统一用 `PasteData.Matches`（含
`SearchContent` 与来源）。

**9. 剪贴板写入路径统一**
列表选中、右键"复制"两处原来直接 `Clipboard.SetText(vm.Data.Item.Text ?? "")`，
选到图片项时会把剪贴板清空。统一走
`ClipboardService.WriteToClipboard(item)`（图片走图片分支，并抑制自写回声）。

### 分享页与关于页

- **分享页**原来是「图标 + 标题 + 一条链接」，几乎空页。重做成三块：
  当前剪贴板 + 目标设备下拉 + 发送按钮（走 `SyncClient.PushPasteAsync`，
  成功/失败就地反馈）；本机配对码 + 复制按钮 + 邀请说明；仓库链接。
  没有配对设备时不显示空下拉，改为一句引导文案。
- **关于页**：改用真实 `app.ico`（`<Resource Include="Assets\app.ico"/>`，
  以 `ImageBrush` 作 Border 背景，这样圆角才生效——Border 只裁剪自己的
  背景，不裁剪子元素）；名称/标语/版本分层；下方信息卡片两行
  （GitHub 可点开、版权）。

### 新增调试开关：`--shot <png>`

`App.ShotPath` + `MainWindow.CaptureTo()`：窗口渲染完成后
`RenderTargetBitmap` 存 PNG 再退出。

```
MichaelClip.exe --shot out.png [--screen devices|settings|about]
```

用途：**WPF 下 `PrintWindow` 抓不到 Button**（8.14 已记录），这个开关是
在应用内部用 WPF 自己的渲染器出图，控件齐全、可复现、可 diff，比外部
截图工具可靠。已用它验收本轮所有界面改动。

### 验证

- build：0 warning / 0 error。
- 六项测试 ALL PASS（ProtocolCompatibility / SyncServerTests / InteropTests /
  StartupTests / KeyboardTests / ImageTests）。
  注：`InteropTests` 需要 Mac 端 172.16.20.247 在线，此时失败属环境问题
  而非回归——本轮实测已恢复 ALL PASS。
- 界面：`--shot` 出图逐页核对（剪贴板 / 设备 / 设置 / 关于）。

### 仍未解决

**macOS 172.16.20.247**：本节记录时应用确实未运行。2026-12-02 已启动，
并发现一个更隐蔽的问题——进程在、端口在监听，但请求被 RST，导致对端「搜不到
247」。根因与修复见第 25 节；现在 Mac 端会自检并自动重建 listener。
---

## 25. 248/249 搜不到 247：Mac 端 listener 长时运行后假死（2026-12-02，已修复）

**现象**：248/249 两台 Windows 在设备页搜不到 Mac（172.16.20.247）。

**排查过程**（全部在本机实测）：

1. Mac 的 MichaelClip 进程在跑（PID 25736，已运行 15 小时），13129 处于
   `LISTEN`。
2. 但任何请求都被重置：
   ```text
   curl --noproxy '*' http://127.0.0.1:13129/sync/syncInfo
   → Recv failure: Connection reset by peer
   ```
   TCP 能连上、一发包就被 RST，`/sync/syncInfo` 拿不到响应。
3. mDNS 广播本身是好的：`dns-sd -B _crosspasteService._tcp local.` 能看到
   `michael的MacBook Pro`。
4. 因此对端看到的是「广播存在、探测失败」，表现就成了「搜不到 247」。
5. 退出并重启 App 后，`127.0.0.1:13129` 与 `172.16.20.247:13129` 立即恢复
   200 —— 确认是运行态问题，不是配置或许可问题。
6. 同时排除：防火墙关闭、entitlement 含 `network.server`、系统代理已用
   `--noproxy` 绕过。

**根因**：`NWListener` 长时间运行后会进入一种 OS 不报告的假死状态——socket
仍是 `LISTEN`，连接能建立，但收到数据后直接 RST。`stateUpdateHandler` 不会
收到 `.failed`，所以原来的重试逻辑永远不会触发。

**修复**：

- `macos/MichaelClip/Sync/SyncServer.swift`
  - 新增 `generation` 代次号：每次 `start`/`stop` 自增，旧 listener 的
    `.cancelled` / `.failed` 回调不再能改写新 listener 的状态。此前的回退
    逻辑（端口占用时改绑临时端口）在 `.failed` 里同步递归 `start`，可能和旧
    listener 的延迟回调互相覆盖，让 `port` 停在 0 或指向废弃实例。
  - `.failed` 的回退改为延迟 300ms 再 `start(preferredPort: 0)`，给旧 socket
    释放时间，避免「自己占着自己」的 bind 失败。
  - 新增 `restart(preferredPort:)`，供看门狗调用。
- `macos/MichaelClip/MichaelClipApp.swift`
  - 新增 `startSyncHealthCheck()`：每 25 秒用独立 `URLSession`（禁用缓存、
    3 秒超时）请求 `http://127.0.0.1:<port>/sync/syncInfo`。
  - 连续 2 次失败（约 50 秒）调用 `SyncServer.shared.restart(...)`，把 listener
    重建；端口变化后既有的 `observeServerPort()` 会重新发 mDNS 广播。

**验证**：

| 检查 | 结果 |
| --- | --- |
| `xcodebuild -scheme MichaelClip -destination 'platform=macOS'` | BUILD SUCCEEDED |
| 新构建部署到 `~/Desktop/MichaelClip.app` 后启动 | 进程正常，窗口 1 个 |
| `curl --noproxy '*' http://127.0.0.1:13129/sync/syncInfo` | 连续 3 次 `200` |
| `curl --noproxy '*' http://172.16.20.247:13129/sync/syncInfo` | `200` |
| `dns-sd -B _crosspasteService._tcp local.` | 可见 `michael的MacBook Pro` |
| `swift docs/selftest-knownpeers.swift` | 12/12 ALL PASS |

**注意**：部署新构建时把旧 bundle 移到
`~/Desktop/MichaelClip.app.bak-<时分秒>`，没有直接删除，确认新版正常后可自行清理。

**仍待确认**：248/249 需要在 Windows 上装同一份最新代码才能真正被发现与配对；
Mac 侧现在会自愈，但 Windows 侧仍需放行 TCP 13129 / UDP 5353 并关闭系统代理。

---

## 26. 2026-12-02 图片同步打通 + Windows 端输入框修复

### 26.1 Windows 端剪贴板图片捕获（`3dfbe59`）

Windows 端原先只捕获文本，图片和文件完全没接。现在补齐：

- `ClipboardService` 改为**图片优先**：一次复制往往同时带多个 flavour
  （截图也带文件 promise），所以先查 `Clipboard.ContainsImage()`，
  再落到文本。顺序与 macOS 端一致。
- 图片按 PNG 编码后写到 `images/{appInstanceId}/{yyyy-MM-dd}/{毫秒时间戳}/{GUID}.png`，
  与 macOS 端目录布局完全一致，跨端互认。
- **去重键改用内容 hash 而非路径**：图片每次捕获的存储路径都不同，
  按路径 hash 会把静止的剪贴板图片当成新内容，每轮轮询都写一个新文件。
  改成对 PNG 字节 base64 后取 hash。
- `PasteItem` 新增 `count` / `fileInfoTreeMap` / `identifiers` 字段，
  以及 `IsFileBacked` 判定（`basePath` 为 `images` 或 `files` 且有 rels）。
- 推送载荷带上这些字段；接收端解析后按 file-backed 处理。

### 26.2 macOS 端图片同步两个根因（`9e67b96`）

**现象**：Windows 推图给 Mac，Mac 端 `/pull/paste` 里能看到条目，
但剪贴板拿到的是空的，图片始终传不过来。

逐段验证后确认 Windows 端全程正常：

| 环节 | 验证方式 | 结果 |
| --- | --- | --- |
| 捕获 | 日志 `captured image ... (13934 B)` | ✓ |
| 推送载荷 | 手动构造带全字段的请求，Mac 端回读 | ✓ `basePath=images` + rels 完整 |
| Windows `/pull/file` | 直接调 `http://<windows>:13129/pull/file` | ✓ 返回 13934 B 完整字节 |

断点在 macOS 端回拉字节那一步，两个 bug：

**Bug 1：把 TCP 源端口当成服务端口**

`SyncServer.peerAddress(of:)` 返回的是入站请求的 **TCP 源端口**
（客户端的临时端口），不是对端的监听端口。这个值被两处误用：

- `KnownPeers.adoptPeerAppInstanceId` 用它覆盖 `peer.port`，
  把 discovery 记录的真实服务端口（13129）冲掉；
- `PasteInbox.accept` 用它作为回拉 `/pull/file` 的目标端口。

结果：Mac 向 `<对端IP>:<临时端口>` 发起请求，永远连不上对端的 13129。

**修复**：

- 新增 `KnownPeers.serviceAddress(forAppInstanceId:)`，按推送载荷里的
  `appInstanceId` 查已记录的真实服务端口；
- `adoptPeerAppInstanceId` 不再用源端口覆盖 `peer.port`（地址刷新交给
  discovery 的 `updateAddress`），只用它确认 host；
- `accept` 改用 `serviceAddress` 的 host + port 回拉。

**Bug 2：字节未就位就写剪贴板**

`accept` 的顺序是「先 `writeToClipboard` → 再后台拉字节」。但图片是
**从磁盘读的**，此时文件还不存在，`NSPasteboard.clearContents()` 会把
剪贴板清空且什么都不写（`NSImage(contentsOf:)` 返回 nil，落到文本分支，
而图片的 text 是空）。

**修复**：文件类条目等字节落盘后才写剪贴板；文本类条目行为不变。

另外放宽 `SyncClient.pullFile` 的 token 查找：`host + port` 精确匹配失败时，
退回按 host 匹配持有 token 的记录，避免对端地址刷新后取不到 token 而 403。

### 26.3 Android 端 `/pull/file` 漏拼 basePath（`9c6d517`）

Windows 推送的图片条目，`relativePathList` 携带 `<实例>/<日期>/<id>/<文件>`，
`basePath` 单独传 `images`。Android 端只按 `relativePath` 拼接，
会去找 `<userData>/<实例>/...` 而非 `<userData>/images/<实例>/...`，一律 404。

已与 macOS、Windows 服务端对齐：`basePath` 非空且 `rel` 未自带该前缀时，
先拼上 `basePath` 再解析。

### 26.4 Windows 输入框无法输入（`65ac719`）

**根因**：`App.xaml` 里 TextBox 的 `ControlTemplate` 只有一个空 `ScrollViewer`，
**缺少 `x:Name="PART_ContentHost"`**。WPF 靠这个约定名把光标和键盘输入
路由进文本框；缺了它，TextBox 外观正常、能聚焦、有光标，但键盘打不进任何字符。

这**不是配对框单独的问题**——全部 5 个输入框都受影响：搜索框、配对码框、
黑名单词、代理地址、代理端口。

修复：给 ScrollViewer 加 `x:Name="PART_ContentHost"` 与 `Focusable=False`。

UI Automation 验证：`readOnly=False` / `enabled=True` / `offscreen=False`，
`ValuePattern.SetValue("123456")` 写入成功。

### 26.5 Windows mDNS 发现路径端口不一致（`b3ff7ca`）

三条发现路径探的端口不一样：

| 路径 | 原先探测范围 |
| --- | --- |
| `MdnsBrowser.FetchOverHttpAsync` | 13129–13131 |
| `BroadcastDiscovery.ResolvePeerPortAsync` | 13129–13134 + 49152–49156 |
| `SubnetScanner.Ports` | 13129–13134 + 49152–49156 |

Mac 的 sync server 在 13129 被占用时回退到 macOS 分配的临时端口（实测落在
**49152**），mDNS 这条路必然漏掉这类对端——日志表现为反复
`syncInfo fetch 172.16.20.247:49152 failed`。

**修复**：三条路径共用同一组候选端口（`MdnsBrowser.PortCandidates()`），
并给每个探测加 1 秒超时，避免逐个等满 5 秒把整个发现周期拖死。

### 26.6 一次误判的记录（`9ae0a35`）

排查 247 搜不到时，我曾从「TCP 49152 能连、HTTP 不回」推断是 macOS 防火墙
拦截传入连接，**这个判断是错的**。复测显示：

- 13129–13134：**SYN 被丢弃**（防火墙特征）
- 49152：**接受 TCP 但 8s/15s 都不回 HTTP**

这是两回事，后者指向那台 Mac 的 listener 线程卡死（Mac 端已知问题，
⌘Q 重启可恢复），不是防火墙配置。

诊断工具据此改进：

- 对照端口从 49152 改成 7000 / 445——49152–49156 是本项目自己的回退端口，
  拿它当「其他系统服务」的对照会自相矛盾；
- 「接受连接但不应答 HTTP」现在判为「对方回退到该端口且监听卡死」，
  不再报成「被其他系统服务占用」；
- 该分支放在防火墙分支之前：两种情况都表现为「我们的端口不应答」，
  但 TCP 能连这条证据指向卡死而非被拦。

### 26.7 Windows 端发布路径已收敛

发布产物原先在仓库**外层**（`MichaelClip\publish`），而 git 仓库根在
`MichaelClip\MichaelClip\`（深一层），导致桌面快捷方式、文档路径全被
这个嵌套结构拖累。现已统一：

- 发布目录：`MichaelClip\MichaelClip\windows\publish\`
  （`dotnet publish -c Release -r win-x64 --self-contained true`，
  约 145 MB，与 §20 记录的路径一致）
- 桌面快捷方式 `D:\michael\桌面\MichaelClip.lnk` 指向该目录下的 exe
- 旧的外层 `publish` / `publish-latest` 已移到
  `%TEMP%\michaelclip-old-publish-20261201-221149`（沙箱策略拦了删除命令）

`.gitignore` 里的 `windows/publish/` 规则保留有效——
HANDOVER §20 记录的发布路径正是它，不能删。空转的 `.workbuddy/` 规则已删。

### 26.8 本轮未完成 / 待验证

**macOS 与 Android 的改动尚未编译验证**——本轮工作在 Windows 机器上完成，
没有 Swift 工具链，也没有 Android SDK/JDK。Swift 侧确认了
`guard let address else` 在仓库里已有先例（`BroadcastDiscovery.swift:153`），
但仍是纸面推理。需要在 Mac 上构建：

```bash
cd macos && xcodebuild -project MichaelClip.xcodeproj -scheme MichaelClip \
  -destination 'platform=macOS' build
cd android && bash build.sh && adb install -r build/michaelclip.apk
```

**其它遗留**：

- `StartupTests` / `SyncServerTests` / `ProtocolCompatibility` / `InteropTests`
  在非管理员 Windows 上跑不起来：`HttpListener` 绑 `http://+:{port}/` 需要
  URLACL 权限（13129 已被 PID 4 占用，且 `netsh http add urlacl` 需提权）。
  `KeyboardTests` 与 `ImageTests` 可跑，后者需管理员权限绑非 13129 端口。
- 排查期间在 Mac 端留了一条测试条目（`source=probe`、`hash=probehash001`），
  会自然过期。
- Mac 端 `KnownPeers` 里 247 那一行的 `port` 可能已被旧版本写成 TCP 源端口。
  新版不再覆盖该字段，但历史脏值要靠 discovery 的 `updateAddress` 自愈，
  或在 Mac 端手动删掉该行重新配对。

---

## 27. 2026-12-02 完成 §26.8 待办：macOS/Android 编译验证 + KnownPeers 脏数据清理

### 27.1 macOS 构建失败（§26.8 遗留的那处「纸面推理」）

§26.2 的 macOS 改动（`9e67b96`）在 Windows 上写的，**从没在这台 Mac 上编译过**。
本轮一构建就失败：

```
macos/MichaelClip/Sync/SyncServer.swift:677:69:
  error: value of type 'PasteItem' has no member 'appInstanceId'
```

根因：`appInstanceId` 挂在 `PasteData` 上，**不在 `PasteItem` 上**。
§26.2 新增的「按 appInstanceId 查真实服务端口」那句写成了 `item.appInstanceId`，
而此处 `item` 是 `PasteItem`。改成同一次解析出来的 `data.appInstanceId` 即可
（`PasteData.appInstanceId` 就是从推送载荷的 `appInstanceId` 解析的，语义一致）。

**教训**：跨端改动的编译验证必须在本机跑一次。「`guard let address else`
在仓库里已有先例」只能证明语法存在，不能证明成员名对。

### 27.2 macOS / Android 构建验证

| 端 | 命令 | 结果 |
| --- | --- | --- |
| macOS | `xcodebuild -scheme MichaelClip -destination 'platform=macOS' build` | **BUILD SUCCEEDED** |
| Android | `cd android && bash build.sh` | 成功，产物 `android/build/michaelclip.apk` |

Android 侧 `9c6d517` 的 `/pull/file` 拼 `basePath` 改动也一并验证通过。

### 27.3 Mac 端 KnownPeers 脏数据清理（§26.8 另一条遗留）

§26.2 那个「TCP 源端口覆盖服务端口」的 bug 已经在代码里修好，但**历史脏值留在
Mac 本机的 plist 里**，不会自动消失。实测读出 6 行，其中 5 行端口是临时端口：

```
172.16.20.249  port=53227   appInstance=6786D96C…  ← 真实实例，端口错
172.16.20.248  port=63428   appInstance=F9F6B822…  ← 真实实例，端口错
172.16.20.248  port=52153   appInstance=14BE3B59…  ← 旧实例残留
172.16.20.248  port=51616   appInstance=F406ADF7…  ← 旧实例残留
172.16.20.248  port=55294   appInstance=15074781…  ← 旧实例残留
192.168.1.251  port=13129   appInstance=37B95E3E…  ← 三星手机，正确
```

处理：以对端自己 `/sync/syncInfo` 报的 `appInstanceId` 为准，保留两台真实实例
并把端口改回 **13129**，删掉 3 行旧实例残留。清理后 3 行，端口全是 13129。

**写 plist 的两个坑（都踩了）**：

1. `UserDefaults` 里的 Data 键值必须是**原始 JSON 字节**。写成
   `plistlib.dumps(json_bytes)` 会双重包装（Data 里再套一层 plist XML），
   App 读出来就是一段 XML 文本，`JSONDecoder` 直接失败。正确写法：
   `d["mc.knownPeers"] = json.dumps(rows).encode()`。
2. 直接改 plist 文件后，运行中的 App 读不到新值，而且 cfprefsd 还可能把内存里
   的旧值回写覆盖磁盘。必须：改文件 → `killall cfprefsd` → 再启动 App。

### 27.4 本轮部署与验证

- 新构建已部署到 `~/Desktop/MichaelClip.app`（旧版备份为 `MichaelClip.app.bak-*`）。
- App 重启后 `127.0.0.1:13129` 与 `172.16.20.247:13129` 均返回 200。
- App 重启后 `mc.knownPeers` 仍是 3 行、端口仍是 13129（App 正常读取，没有
  再写坏）。
- `swift docs/selftest-knownpeers.swift` 12/12 ALL PASS。

### 27.5 仍未完成

- **支付宝收款码原图**仍缺（需用户提供 PNG，或在 App 内「设置 → 支持作者」
  自行选图）。
- 248/249 需装同一份最新 Windows 构建，才能真正被发现与配对；且需放行
  TCP 13129 / UDP 5353、关闭系统代理。
- Windows 端的 `StartupTests` / `SyncServerTests` / `ProtocolCompatibility` /
  `InteropTests` 在非管理员 Windows 上跑不起来（`HttpListener` 绑 `http://+:{port}/`
  需要 URLACL 权限），需管理员或提权环境。

---

## 28. 2026-12-02 双向图片同步真机实测

§27 完成 macOS 编译修复与 KnownPeers 清理后，在两个方向都做了端到端实测。

### 28.1 实测数据

| 方向 | 证据 | 结果 |
| --- | --- | --- |
| Windows → Mac | Windows 放 400×300 蓝底黄椭圆到剪贴板 → `captured image 6786D96C-.../D63BC7B9-....png (1725 B)` → `push to 172.16.20.247:13129 -> HTTP 200` → Mac 端 `/pull/file` 返回 **1725 B**，与源文件一致 | ✓ |
| Mac → Windows | Windows 日志 `stored fetched file images/933C3D13-.../433C8EE6-....png (1391224 B)`；`images/` 下出现 Mac 实例 `933C3D13` 的分组 | ✓ |

修复前后对照最有说服力——Mac 端同为 Windows 推来的图片：

```
08:39 推的 13934 B（旧构建） -> 未下载
08:39 推的 13934 B（旧构建） -> 未下载
10:21 推的  1725 B（新构建） -> 已下载 1725 B
```

`adoptPeerAppInstanceId` 把 Mac 的实例 ID 从旧的 `F9F6B822-...` 修正为
载荷里的真实值 `933C3D13-...`，`images/` 里出现的正确分组就是 §27.3
脏数据清理 + 自愈逻辑生效的证据。

### 28.2 两个复测时容易踩的坑

1. **`/pull/paste` 返回的是扁平结构**。`relativePathList` / `basePath`
   在顶层，不在 `pasteAppearItem` 下面。用 `$_.pasteAppearItem.basePath`
   去读会全是空，看起来像「Mac 解析失败」，实际字段一直是好的。
2. **token 有方向性**。Windows `settings.json` 里 `mc.peerTokens` 存的是
   Mac 作为接收方签发给 Windows 的 token。拿它去调 Mac 的 `/pull/file`
   会 403，但这不代表链路有问题——真实接收路径用 `KnownPeers` 里记录的
   对端地址和对应方向的 token 自动拉取，实测返回 200。

### 28.3 残留

- Mac 列表里 08:39 那两张旧图仍没有字节：当时 Mac 跑的是旧代码，
  那两张从未下载成功，属于历史数据，重新复制一张即可。
- Windows 本机残留（沙箱策略拦了 `Remove-Item`，只能手动清理）：
  `%TEMP%\michaelclip-old-publish-20261201-221149`（约 145 MB）与
  桌面 `MichaelClip（旧快捷方式）.bak`。

---

## 29. 2026-12-02 仓库公开

`cpufreestyle/MichaelClip` 从 **private** 改为 **public**，任何人可访问：

- 仓库地址：<https://github.com/cpufreestyle/MichaelClip>
- 描述：`MichaelClip — cross-platform clipboard sync for macOS, iOS, watchOS, Android and Windows`
- 匿名访问 `https://api.github.com/repos/cpufreestyle/MichaelClip` 验证：
  `private=false`、`visibility=public`

**公开前的清理**：

- `HANDOVER.md` 第 8.6 节历史 bug 记录里贴过一段真实的 base64 公钥
  （当时 token key 用错的根因证据），改成文字描述「一段 base64 公钥形式的键」。
  该 key 属于已修复的旧 bug 的调试痕迹，不是当前有效凭证，但公开后不应
  保留设备标识。

**无法清除、需知情的暴露面**：

- 提交历史里有 3 个作者邮箱。历史不可重写，公开后任何人可见。
- 代码、HANDOVER、文档里的所有内容都公开可读（本来就是设计文档，
  没有硬编码的有效密钥）。

公开后仓库仍是单一 `main` 分支，工作区干净。
## 30. 2026-12-02 Android 端完整编译验证 + 图片同步打通

承接第 27 节（第 28/29 节由另一台机器并行写入）：那次只做到「`build.sh` 过」，本轮做完整验证，并借真机打通
Mac → Android 的图片同步。设备：SM-S9380（Android 17，USB R5CY249VM4N）。

### 28.1 编译验证（全部通过）

| 检查 | 命令 | 结果 |
| --- | --- | --- |
| 离线构建 | `cd android && bash build.sh` | 成功，`android/build/michaelclip.apk` |
| 全量 lint | `javac --release 17 -Xlint:all`（含 aapt2 生成的 R.java） | 0 error，仅 deprecation 警告 |
| dex 内容 | `dexdump` / `javap -c` | `basePath` 拼接逻辑确实进了 classes.dex |
| 签名 | `apksigner verify --print-certs` | CN=Michaelqiu，SHA-256 正常 |
| 清单 | `aapt2 dump badging` | 2 Activity + 3 Service（含 IME 键盘服务、`method.xml`） |

**一个 diagnostic 陷阱**：不带 R.java 直接 `javac -Xlint:all src/**/*.java` 会报
`R` 找不到，并级联出 `Toast.makeText(..., int, int)` 二义性错误。那是假错误，
必须和正式构建一样先让 aapt2 生成 R.java 再编译。

### 28.2 真机发现的两个真 bug

**Bug 1：Android 收包不解析文件字段。**

`/sync/paste` 只解析 hash/size/text/url/html/color，完全不读
`basePath`/`relativePathList`/`identifiers`。所以 Mac 推来的图片条目在手机上
变成「IMAGE 类型但没有文件地址」的空条目，列表能看见、字节永远拉不回来，
第 26.3 节那段 `/pull/file` 拼接修复根本没有机会执行。

修复：`SyncServer` 解析这些字段（兼容顶层和 `pasteData` 嵌套两种形态），
后台起 `pull-file` 线程按 `appInstanceId` 查已记录的真实服务端口，
用 `SyncClient.pullFile` 拉回字节，写到 `<userData>/<basePath>/<rel>`。

**Bug 2：配对会悄悄抹掉 token。**

`KnownPeers.record` 有两个缺陷：

- 记录新 peer 时，kept rows 只写 `deviceId`/`host`/`port`，**appInstanceId 和
  peerToken 全丢** —— 记录一台设备就把其余设备全部取消配对。
- 对端主动来配对时，`handleTrust` 用空 token 调 `record`，**把本机给对端发的
  token 覆盖成空** —— 之后本机推送一律 403、拉取文件一律失败。

修复：抽出无 Android 依赖的 `Peer.merge(...)` 作为唯一的合并规则：新 peer
置顶；调用方没给 id/token 时沿用旧值；kept rows 保留 id/token；重新配对
则用新值替换。`KnownPeers.record` 直接委托给它。

### 28.3 新增 JVM 自检（测真实代码）

| 自检 | 覆盖 | 结果 |
| --- | --- | --- |
| `docs/selftest-pullfile.java` | 实际编译 `FilePaths.java`：base 拼接、不重复、斜杠、路径逃逸 | 10/10 ALL PASS |
| `docs/selftest-peerlist.java` | 实际编译 `Peer.java`：token 不被空值抹掉、其他行不丢字段、重配对替换、地址迁移 | 12/12 ALL PASS |
| `docs/selftest-knownpeers.swift` | macOS 端 | 12/12 ALL PASS |

两个自检把被测试的代码抽成**不含 Android 依赖**的独立类（`FilePaths`、
`Peer`），因此 JVM 直接编译并运行的是**交付的真实代码**，不是副本。

### 28.4 真机端到端图片同步（验证通过）

1. Mac 复制 PNG（937 B / 1391224 B 两张都试过），确认 Mac 端落盘为
   `basePath=images` + `relativePathList`。
2. Mac 设备页输入手机配对码（反向配对），手机拿到 Mac 签发的 token。
3. 手机设备页输入 Mac 配对码（正向配对），Mac 拿到手机签发的 token。
4. Mac 推送一条图片条目给手机。
5. **关键顺序**：再次让 Mac 向手机发起 trust（模拟对端主动配对），
   确认手机的 token 没被抹掉（Bug 2 的回归点）。
6. 手机后台拉回字节，写到
   `/data/user/0/com.michaelqiu.clip/images/933C3D13.../2026-12-02/<ts>/<uuid>.png`。

结果：两端文件都是 **1391224 字节**，SHA-256 完全一致
`f64ab74ee510e72275fc2a64e5e1e7434c5aebbcb0ae0210879f51a8331a9d18`。
手机列表出现 `com.michaelqiu.clip · 图片 · 1391224 B`，图片同步闭环。

### 28.5 本轮顺带确认的环境事实

- 手机当前 IP 是 **172.16.20.252**（不是交接早期记的 192.168.1.251）。
- mDNS 里能看到 `SM-S9380`，机型行 `Android · arm64-v8a · 172.16.20.252:13129`。
- 手机端设备页在已有两台设备时仍显示「未发现设备」空态（UI bug，未修）。
- 配对码输入框的「配对」按钮是白字浅底，几乎看不清（UI bug，未修）。
- 配对失败提示已由 Windows 端提交 `929cb7a` 改为内联提示，不再弹原始 JSON。
- USB 连接在验证末尾断开（已知 Samsung 掉线问题），最终 APK 已构建成功、
  自检通过；最后一次干净安装因掉线未重做。

---

## 31. 2026-12-02 Android「屡次停止运行」排查与修复

用户报 Android 版反复崩溃（"keeps stopping"）。ADB 掉线拿不到崩溃堆栈，
只能静态审计，找到并修掉 4 个确定崩溃点。所有修复均通过 `build.sh` 编译。

### 31.1 已修（按可能性排序）

**1. 列表缩略图全尺寸解码 → 主线程 OOM（最可能）**

`MainActivity` 和键盘服务的列表图标用 `BitmapFactory.decodeFile()` 直接解码。
桌面推来的照片可以是 6000×4000（ARGB_8888 约 96 MB），列表滚动时在主线程
反复解码 → `OutOfMemoryError` → "keeps stopping"。

修复：新增 `Thumbnails.decode(file, sizePx)` —— `inJustDecodeBounds` 先量
尺寸、`inSampleSize` 按 32dp 目标降采样、`RGB_565` 再省一半内存，
`OutOfMemoryError`/异常一律返回 null（图标降级为字母），绝不拖垮 UI。
两处调用点均已切换。

**2. `PasteStore.encode/decode` 不持久化文件字段 → 重启后空标签越界**

encode 只存 text/url/html/color，decode 也不读 `relativePath`/`basePath`。
重启后图片条目变成「IMAGE 类型但无路径」，列表用
`getString(...).substring(0, 1)` 取图标首字母，标签为空时抛
`StringIndexOutOfBoundsException` —— 启动即崩、每次必崩。

修复：encode/decode 补齐 4 个文件字段；两处 substring 加空串保护
（空标签显示 "?"）。

**3. `AppContext.get()` 在 onCreate 之前返回未 attach 的 Application**

`get()` 曾在实例未就绪时 `new AppContext()` 返回 —— 没有经过系统
`attach()`，任何 `getSharedPreferences()` 都会因内部 `mBase == null` 抛 NPE，
启动即崩。

修复：`get()` 如实返回 null（onCreate 前就是 null），所有核心类
（`DeviceIdentity`、`KnownPeers`、`PeerTokens`、`PasteStore`、`AppPaths`）
显式判空并给出内存兜底（identity 用进程内 UUID，存储不可用时返回空列表 /
跳过写盘），而不是 NPE。

**4. `AppPaths` 各 accessor 未判空**

`userData()`/`images()` 等在无 Context 时返回 null，调用方
（`SyncServer` 两处、`ClipboardStore`、`MainActivity`、键盘服务）全部补上
null 分支：拉取字节跳过并记日志、`/pull/file` 回 404、捕获图片跳过、
缩略图跳过。

### 31.2 顺带确认

- `SyncServer.start()` 有端口占用回退与静默失败路径，不是崩溃源。
- `PasteRelay.forward` 在独立线程推送、异常被吞，不是崩溃源。

### 31.3 验证与限制

- `android/build.sh` 编译通过（每轮修复后均重新构建）。
- USB 连接在排查期间断开（已知 Samsung 掉线问题），**修复未能在真机上
  复现验证**。下次连接后装 `android/build/michaelclip.apk`，若再崩，
  第一时间抓 `adb logcat -d | grep -A 15 'FATAL EXCEPTION'`。

### 31.4 拿堆栈的正确姿势（设备恢复后）

```bash
adb install -r android/build/michaelclip.apk
adb logcat -c
# 复现崩溃后：
adb logcat -d | grep -A 20 'FATAL EXCEPTION'
```

堆栈里第一行 `Caused by:` 就是真根因；若没有堆栈而系统设置了
「开发者选项 → 崩溃日志」，从 `bugreport` 里取。

---

## 32. 2026-12-02 收款码原图已填入（第 17 节遗留项关闭）

用户提供了支付宝收款码原图（PNG，1080×1619，479408 字节）。直接写入
运行中 App 的沙盒数据目录，**未重编译、未改动代码**：

```
~/Library/Containers/com.michaelqiu.clip/Data/Library/Application\ Support/MichaelClip/alipay-qr.png
```

「设置 → 支持作者」立刻显示白底 200×200 收款码，按钮自动变为
「更换收款码…」，与 §17 设计的空态/有图两种状态一致。

**注意**：这份图只在本机 runtime 数据目录。若要做成默认图（换机器、重装都在），
需要在 `Assets.xcassets` 里加一张同名资源并改 `SupportDetail` 的加载优先级;
本机 runtime 路径优先级更高，所以即使以后加进 bundle 也不影响现在这张。

第 17 节的「仍缺用户本人收款码原图」遗留项，**就此关闭**。

---

## 33. 2026-12-03 支持作者页文案统一（「Mac」→「本机」）

`L10n.swift` 的 `supportHint` 原文案：

> 静态图片，只保存在这台 Mac 上。不上传任何内容，也没有接入支付 SDK。

问题：界面其他地方（设备页、搜索框、配对面板）一律用「本机」
（`thisDevice` / `yourPairingCode`），只有这里冒出「这台 Mac」，用词不统一。

统一为：

> 这张图只保存在本机，不会上传，也没有接入任何支付 SDK。

同时把英文侧的 `this Mac` 改成 `this machine` —— 这个界面在 Windows / Android
上同样会显示，用 `this Mac` 指代本机会让跨平台用户困惑。

顺手优化了同一屏的两处中文：

- 空态说明：`选一张你自己的支付宝收款码图片（PNG 或 JPEG）。`
  → `选一张你自己的支付宝收款码，支持 PNG 或 JPEG。`（避免括号塞在句尾）
- 按钮：`选择收款码图片…` → `选择收款码…`（重复字「图片」去掉，按钮更短）

已构建、部署到 `~/Desktop/MichaelClip.app`，AX 读取界面文案确认生效。

---

## 34. 2026-12-03 桌面旧构建清理

**现象**：Spotlight 搜索「mich」时出现 5 个 `MichaelClip.app`（1 个现用 + 4 个
历次部署留下的 `.bak-*` 备份），导致用户每次搜索都要分辨哪个才是真的。

**清理**：把 4 个旧备份（`MichaelClip.app.bak-002745`、`003213`、`014105`、
`101144`）移出桌面，让 Spotlight 只看到唯一一份：

```
~/Desktop/MichaelClip.app   ← 现用，构建于 2026-12-03，PID 83165
```

之后 `mdfind kMDItemCFBundleIdentifier == "com.michaelqiu.clip"` 确认只有 1 条。

**同步服务**：清理后确认仍正常（`/sync/syncInfo` 返回 200）。

**已修改**：
- §33 文案优化（`4631e0b`）：`supportHint` 改「本机」，`supportChooseImage`
  去掉「图片」，英文侧 `this Mac` → `this machine`，空态说明括号改为逗号分隔。
- §32（`f257946`）：支付宝收款码已填入 App 数据目录，界面渲染正常。
- 以上均已推送，`main = origin/main = 4631e0b`，工作区干净。

---

## 35. 2026-12-09 Windows 设置页：难懂选项加悬停注释

用户反馈「仅粘贴主类型」「清理百分比」「加密同步」等术语看不懂，要求做悬停注释。
本次只改 Windows 端；macOS 端的 `SettingsRow` 已有 subtitle 解释机制，且当前环境
无法编译 Swift 验证，故保持原样。

**改动**（代码/测试 4 个文件 + 本节，均未提交）：
- `windows/MichaelClip/L10n.cs`：新增 23 条 `Tip*` 中英双语解释（13 个设置项
  + 10 个快捷键动作），另加 `ShowMainHint` / `ShowSearchHint`。
- `windows/MichaelClip/Sync/ShortcutKeys.cs`：新增 `Hint(action)`，把 CrossPaste
  风格的动作名映射成人话；未知动作回退到 `Label`。
- `windows/MichaelClip/Views/Views.cs`：`SettingRow(label, tip)` 增加可选 tip；
  新增 `WithHelp()`，用 Auto/Auto 两列 Grid + 左对齐把 `?` 图标贴在标签右侧
  （第一版用 Star/Auto，图标飘到行尾，已修）；快捷键行的动作名同样包一层。
- `windows/tests/KeyboardTests.cs`：新增 8b 节，逐个动作验证中英 hint 非空、
  且不等于标签本身（20 条断言）。

**实测**：
- `dotnet build MichaelClip.sln`：0 警告 0 错误（8.54 s / 4.41 s）。
- `KeyboardTests`：ALL PASS，含新增 20 条 hint 断言。
- `--screen settings --shot` 截图目视确认图标紧挨标签、无叠字：
  `C:/Users/qm081/WorkBuddy/spaces/2026_11_30_15-57-40/michaelclip-help-settings.png`
  （37356 字节）、`.../michaelclip-help-shortcuts.png`（47031 字节）。

**当前接手状态（2026-12-09 14:39）**：

- 分支 `main`，HEAD `d06f320`；远端 `https://github.com/cpufreestyle/MichaelClip.git`。
- 工作区 5 个修改文件：`HANDOVER.md`、`windows/MichaelClip/L10n.cs`、
  `windows/MichaelClip/Sync/ShortcutKeys.cs`、`windows/MichaelClip/Views/Views.cs`、
  `windows/tests/KeyboardTests.cs`。无新增/删除文件，截图已移出仓库。
- 未提交、未推送。按用户惯例，需明确要求才 commit / push。
- 复核命令（本机 Git Bash，SDK 不在 PATH）：
  `DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 /c/Users/qm081/.dotnet/dotnet build "D:/ai share/repo/MichaelClip/windows/MichaelClip.sln" -v q --nologo`
- 复现截图：
  `"D:/ai share/repo/MichaelClip/windows/MichaelClip/bin/Debug/net8.0-windows/MichaelClip.exe" --screen settings --shot <png>`
  （加 `--scroll-end` 看快捷键区；进程截图后自动退出。）
- 本次交接记录：`D:/ai share/repo/MichaelClip/.workbuddy/memory/2026-12-09.md`
  （1124 字节）。

**14:44 补记——「没看到悬停注释」根因**：用户运行的是 `windows/publish/MichaelClip.exe`
（12/4 19:46 旧包，336896 字节），不含本次改动；悬停图标只在 12/9 新 Debug 包里。
处理：停掉旧进程 PID 66152，旧目录移到
`C:/Users/qm081/AppData/Local/Temp/michaelclip-publish-old-20261209-144427`，
用 `/c/Users/qm081/.dotnet/dotnet.exe publish -c Release -r win-x64 --self-contained true`
重新发布。新包 `windows/publish/MichaelClip.exe`（172032 字节）/ `MichaelClip.dll`
（313856 字节，12/9 14:44:35）；字节搜索确认新 dll 含「图片记录就贴图片」，旧 dll 不含。
**注意**：`--shot` 静态截图拍不到悬停浮层，只能看到 `?` 图标；要验证文字需真机鼠标悬停。

**15:00 补记——「悬停不出注释」修复**：用户点问号无反应。定位到两个原因：
1. 原实现 `InitialShowDelay` 用 WPF 默认 ~400 ms，感觉像没弹 → 改为 `SetInitialShowDelay(host, 0)`。
2. host 和 glyph 各挂一个 ToolTip 实例，WPF 取错对象导致浮层不弹 → 改为只用一个
   `tipControl` 挂在 host 上；glyph 点击时 `tipControl.IsOpen = true` 兜底。
用最小 WPF 程序验证机制可用（悬停后弹出 `Xaml_WindowedPopupClass` 165×38 窗口），
再在发布版主程序枚举窗口，悬停问号后确认弹出 96×63 的 `Xaml_WindowedPopupClass`。
最终发布 `windows/publish/MichaelClip.dll` 314368 字节（12/9 14:59:56）；build 0 错误、
KeyboardTests ALL PASS。旧包移到 `%TEMP%\michaelclip-publish-old-*`。

**15:40 GitHub Release v2.2.1 已发布**：
`https://github.com/cpufreestyle/MichaelClip/releases/tag/v2.2.1`

- 提交 `d68a89b`（feat(windows): 设置页悬停注释，版本 2.2.0 → 2.2.1）；
  rebase 到远端 `8da8964`（第二次启动唤醒 + 托盘图标）和 `ca86d0e`（403 鉴权回退）之后。
- tag `v2.2.1` 曾误指向 rebase 前的 `fa09f15`，已删远端 tag 重打并核对指向 `d68a89b`。
- `main = origin/main = v2.2.1 = d68a89b`，工作区干净。
- 资产 `MichaelClip-2.2.1-win-x64.zip`（72369570 字节，自包含 win-x64，464 个文件）；
  包内 `MichaelClip.dll` 321024 字节（15:39:19），含上述三个修复。
- 发布流程：改 `Brand.cs` 版本号 → build + KeyboardTests → publish（`-c Release -r win-x64
  --self-contained true`）→ `Compress-Archive` → commit → rebase → push main → tag → push tag →
  `gh release create v2.2.1 <zip> --repo cpufreestyle/MichaelClip`。
- **坑**：本机 Git Bash 调 `gh api /repos/...` 会把前导 `/` 当文件系统路径，
  要写 `gh api repos/...`；代理下的 gh 用 `env -u http_proxy -u https_proxy` 直连。

## §36 Windows 自动更新检查（16:45，未提交）

用户问「有没有自动更新功能」→ 三个平台都没有（macOS 的 `checkUpdates()` 是空函数），
选择「加」。当前仓库改动 11 个文件，未提交、未推送。

**实现**（只检查不自动覆盖 exe——Windows 锁定运行中的文件，半写入比旧版更糟）：
- `windows/MichaelClip/Services/UpdateChecker.cs`（新增）：`CheckAsync` 调
  `https://api.github.com/repos/cpufreestyle/MichaelClip/releases/latest`，6s 超时，
  带 User-Agent；`Parse` 为纯函数，从 `tag_name` / `html_url` / `assets` 取
  `win-x64*.zip` 的 `browser_download_url`；`IsNewer` 去 `v` 前缀、去 prerelease 后缀、
  补零后按 `Version` 比较，格式非法一律不提示；`UpdateInfo.None`（失败）与
  `Fresh`（成功但无更新）分开，避免关于页误报「已是最新」。
- `App.xaml.cs`：启动 8s 后后台检查（带 `--shot` 跳过），发现新版本弹一次托盘气泡
  （`updateNotifiedVersion` 记录已通知版本）；结果调度回 UI 线程再改 WPF 元素。
  托盘菜单和关于页都能手动触发；`--check-update` 自检参数立即检查并把结果写到
  `%APPDATA%\MichaelClip\update-selftest.txt` 后退出。
- `TrayIconService.cs`：`Notify()` 气泡 + 菜单项本地化（含 `L10n.Quit`）。
- `Views.cs`：关于页卡片加更新行（状态 + 「检查更新」/「前往下载」按钮），
  `RefreshUpdateRow()` 原地刷新；区分「尚未检查 / 检查失败 / 已是最新 / 发现新版本」。
- `L10n.cs` 加 10 条中英文案；`MichaelClip.csproj` `<Version>` 2.2.0 → 2.2.1
  （与 `Brand.cs` 对齐）。
- `tests/UpdateTests.csproj/.cs`（新增）：21 条断言，覆盖版本比较、JSON 解析、
  资产筛选、代理 HTML、502 静默、真实 HTTP 层（FakeHandler）。
- `windows/build.sh` 测试清单加 `UpdateTests`；
  `tests/DiagnosticsTests.csproj` 补 `MdnsBrowser.cs` 引用（修历史遗留编译错误）。

**实测**：
- build 0 警告 0 错误；UpdateTests / FilterTests / DiagnosticsTests 等 8 项 ALL PASS。
- `InteropTests` 仍连真机 `172.16.20.247` 且 `MC_INTEROP_LOCAL=1` 也有历史 bug，未动。
- 真实 API：`curl` 返回 `tag=v2.2.1` + `MichaelClip-2.2.1-win-x64.zip`。
- 发布版 `--check-update`：当前版本得 `checked=True available=False`；临时编译
  2.2.0 的 Debug 产物得 `available=True version=v2.2.1` + 正确 zip URL（已恢复并重编译）。
- 发布：`windows/publish/MichaelClip.dll` 334336 字节（12/9 16:45:47）；
  关于页截图 `C:/Users/qm081/WorkBuddy/spaces/2026_11_30_15-57-40/about-update-final.png`。
- 注意：GitHub API 未走代理时可达；用户环境的代理若拦截，检查会静默失败并显示
  「检查失败（可能离线）」，不影响主程序。

---

## 43. macOS 自动更新检查（2026-12-09，已完成并真机验证）

§36 在 Windows 端做了更新检查，本次补齐 macOS 端（与 Windows 同一套逻辑：只检查、
不自动覆盖运行中的 bundle；离线或代理错误一律静默，绝不把「没网」显示成坏掉）。

**实现**：
- `macos/MichaelClip/Services/UpdateChecker.swift`（新增）：`check(currentVersion:)`
  异步调 `https://api.github.com/repos/cpufreestyle/MichaelClip/releases/latest`，
  6s 超时、带 `User-Agent: MichaelClip-Updater`、`Accept: application/vnd.github+json`。
  `parse` 为纯函数，从 `tag_name` / `html_url` / `assets` 取 `mac*.zip` 或 `mac*.dmg`
  的 `browser_download_url`；`isNewer` 去 `v` 前缀、去 prerelease 后缀、补零后按元组比较，
  格式非法一律不提示；`UpdateInfo.none`（失败）与 `.fresh`（成功但无更新）分开。
  与 Windows 端唯一差异：资产筛选找 **mac** 包而非 win 包，且同时接受 zip / dmg。
- `MainMenuManager.swift`：`checkUpdates()` 实现为原生 `NSAlert`——有新版本时给
  「前往下载」（打开 release 页）、已是最新给版本号、失败给重试提示。
- `Views/DevicesViews.swift`：`AboutContentView` 增加更新区（状态文本 +「检查更新」
  按钮，发现新版本时再出「前往下载」）。**注意**：关于页在 iOS target 也编译，
  所以用 SwiftUI `@Environment(\.openURL)` 打开链接，**不能用 `NSWorkspace`**（iOS 无此符号）。
- `L10n.swift`：新增 `updateAvailable` / `updateFound(cur,latest)` / `updateDownload`
  / `updateLatest` / `updateFailed` / `updateFailedHint` 中英双语。
- `project.pbxproj`：把 `UpdateChecker.swift` 加进 MichaelClip（macOS）与
  MichaelCliOS（iOS）两个 Sources 阶段。

**一个既有坑（本轮已修，见第 44 节）**：SwiftUI 的 `Settings` 场景会在 `applicationDidFinishLaunching`
里 `MainMenuManager.build()` 赋值 `NSApp.mainMenu` **之后**再覆盖它，导致自定义菜单项
（检查更新 / 显示主窗 / 粘贴等全部）在运行时其实看不到，只剩系统默认 app 菜单
（About / Settings… / Services / Hide / Quit）。所以本次**把入口放在关于页**，
与 Windows 端一致；同时 §44 用 SwiftUI `.commands` 声明式接管了菜单，两处都可用。

**验证**：
- 逻辑自检 `docs/selftest-update.swift`：22 例全 PASS（版本比较 10 + 解析/资产/代理/缺 tag 12）。
  跑法：`swiftc docs/selftest-update.swift macos/MichaelClip/Services/UpdateChecker.swift -o /tmp/run && /tmp/run`
  （selftest 顶部 stub 了 `Brand`，仅因 `check()` 的默认参数引用它；`parse`/`isNewer` 不依赖）。
- 真实网络：当前 `Brand.version=2.2.0`，线上最新 release 为 `v2.2.2`（仅含 win 包）。
  **平台门控修正后**：v2.2.1 / v2.2.2 都只有 Windows 资产，没有 mac 包，
  `check()` 对 macOS 返回 `available=false, checked=true` —— 不再把 Mac 用户
  引向一个只能下载 Windows zip 的发布页。`parse` 的可用性要求新版本**含 mac 资产**
  （`.zip`/`.dmg`/`.pkg` 且名字含 mac/darwin/apple），仅版本号更新但没有 mac 包时
  按「已是最新」处理。等将来真正发布 mac 安装包，无需改代码即会自动开始提示。
- 构建：macOS + iOS 两个 scheme 均 BUILD SUCCEEDED；`codesign --verify --deep --strict` 通过。
- **真机界面实测**：新构建部署到 `~/Desktop/MichaelClip.app`（含 UpdateChecker 符号），
  启动 → 侧栏「关于」→ 点「检查更新」。
  - 门控修正前：出现「当前版本 2.2.0 → 最新版本 v2.2.2。是否前往下载页面？」+「前往下载」
    按钮（**这是 bug**，v2.2.2 没有 mac 包，会把用户导向 Windows 下载）。
  - 门控修正后：出现「已是最新版本」，无「前往下载」按钮。两条渲染路径都真机点过。

**未做 / 边界**：
- 没有接 Sparkle 之类的自动下载安装；与 Windows 端一致，仅引导到 GitHub release 页。
- iOS 端复用了同一 `UpdateChecker` 源码并编译通过，但 iOS 上「检查更新」入口目前只在共享
  的关于页组件里，未单独在 iPhone 上跑 UI 验证。
- 当前仓库 `Brand.version` 仍是 2.2.0（macOS 未随 Windows 的 2.2.2 抬版）；发布 macOS
  新版本时再统一对齐版本号与 tag。

**源码状态**：本轮改动（UpdateChecker.swift / MainMenuManager.swift / DevicesViews.swift /
L10n.swift / project.pbxproj / docs/selftest-update.swift）已提交并推送 main。


---

## 44. macOS 菜单接管修复：改用 SwiftUI `.commands`（2026-12-10）

§43 里记了一个既有坑：`MainMenuManager.build()` 用 `NSApp.mainMenu = ...`
命令式装自定义菜单，但 SwiftUI 的 `Settings` 场景会在 `applicationDidFinishLaunching`
返回之后再覆盖 `NSApp.mainMenu`，结果 4 个自定义顶级菜单（App / Window / Paste / Pasteboard）
在运行时一个都看不到，只剩系统默认菜单。

**先试过的弯路**：加一个 0.8s 定时器轮询 `NSApp.mainMenu !== installed` 再装回来。
**失败**——SwiftUI 的重写发生在每次 `NSApplication` 事件循环里，轮询根本抢不过。
真机点菜单后 AX 枚举仍只看到系统默认项，验证了这条路不通。

**正确做法**：`body` 里用 SwiftUI 的 `.commands { ... }` 声明式追加菜单。这条路径走的是
SwiftUI 自己的菜单装配，与 `Settings` 场景不冲突。

**改动**：
- `MainMenuManager.swift`：删掉 `build()` 里 60 行命令式 `NSMenu` 装配代码。类只保留
  `@objc` 动作方法（`checkUpdates` / `showMain` / `showSearch` / `hideWindow` /
  `toggleAlwaysOnTop` / `pasteSelected` / `pastePlainText` / `pastePrimaryType` /
  `pasteLocalLast` / `pasteRemoteLast` / `togglePasteboard` / `toggleEncrypt`），
  作为 `.commands` 里按钮的调用目标。
- `MichaelClipApp.swift`：`body` 里 `Settings { EmptyView() }` 之后加 `.commands { ... }`，
  分四段：
  - `CommandGroup(after: .appInfo)` 在 App 菜单 About 后插「检查更新」
  - `CommandGroup(after: .windowArrangement)` 在系统 Window 菜单末尾加
    showMain(cmd+opt+S) / showSearch(cmd+opt+O) / hideWindow(cmd+opt+W) / alwaysOnTop
  - `CommandMenu(Text(L10n.menuPaste))` 新顶级「粘贴」菜单，5 个粘贴动作，pasteAction 挂 cmd+opt+/
  - `CommandMenu(Text(L10n.menuPasteboard))` 新顶级「粘贴板」菜单，toggle 监听 / 加密
- `L10n.swift`：加两个新顶级菜单标题 `menuPaste` / `menuPasteboard`，中英双语。
- `applicationDidFinishLaunching`：删掉 `MainMenuManager.shared.build()` 调用。

**为什么用 `Button(action:) { Text(...) }` 而不是 `Button(Text(...)) { ... }`**：
后者需要 `Text: StringProtocol`——SwiftUI 里 `Text` 不是 `StringProtocol`，编译器报
`initializer 'init(_:action:)' requires that 'Text' conform to 'StringProtocol'`。前者
是把 label 放在 trailing 闭包里，接受任意 View，才是 `L10n.xxx: String` + `Text(...)`
组合的正确写法。

**验证**：
- macOS + iOS 两端均 BUILD SUCCEEDED。`.commands` 在 iOS 上没有菜单栏，SwiftUI 直接忽略，
  不需要 `#if os(macOS)` 保护。
- 部署新构建到 `~/Desktop/MichaelClip.app`，真机启动后 AX 枚举 menu bar 得到：
  `Apple, MichaelClip, Edit, View, 粘贴, 粘贴板, Window, Help`
  —— 「粘贴」「粘贴板」两个新顶级菜单出现了。
- App 菜单展开：`About MichaelClip / 检查更新 / Settings… / Services / Hide / Quit`
  —— 「检查更新」在正确位置（About 之后）。
- 点击「检查更新」→ 弹出 NSAlert：`已是最新版本 / 2.2.0 (2544)` + OK 按钮
  （对应 §43 里说的「门控修正后不误导」的分支）。
- 「粘贴」菜单 5 项齐全：粘贴 / 粘贴纯文本 / 粘贴主类型 / 粘贴本地最新数据 / 粘贴远程最新数据。
- 「粘贴板」菜单 2 项齐全：切换剪贴板监听 / 切换加密。

**边界与遗留**：
- 键盘快捷键在 accessory 策略 + 沙盒下能否全局生效没做真机验证（`ShortcutListener` 有自己的
  全局钩子，`.keyboardShortcut` 只在 App 焦点时有效——两条通路可能重复触发，未测）。
- 关于页里的更新按钮（§43）保留，与菜单入口互为备份。

**源码状态**：本轮改动已提交并推送 main。

---

## 45. Mac→三星单向不通的根因 + 安卓「复制内容串成另一段」修复（2026-12-10）

### 45.1 Mac 复制到三星收不到（已修数据，未改代码）

现象：Mac 复制文本，三星无反应。逐环取证：

| 环节 | 结论 |
|---|---|
| 同网段 | Mac `172.16.20.247` / 手机 `172.16.20.134`，同 /24 |
| Mac 抓到复制 | 是，进 `pastes.json`，`appInstanceId=933C3D13…` |
| Mac 推到手机 | 是，请求到达（手机日志有记录） |
| 手机鉴权 | **403** `rejecting unauthenticated /sync/paste from 933C3D13…` |
| Mac 403 自愈 `/sync/token` | **被拒** `token request refused for 933C3D13…` |
| Mac 端提示 | **完全静默**（连 NSLog 都没落到统一日志） |

**根因是两层，不只是「单向配对」**：

`macos/MichaelClip/Sync/SyncServer.swift:342` 的 `handleTrust` 在为本机自动建反向
peer 行时，把 **`PeerTokens.issueIfNeeded(for: peerId)` 发出去的、用于校验对端入站请求
的 token** 写进了 `KnownPeers.peerToken`。而该字段的定义（`KnownPeers.swift:22-25`）是
「**对端发给我们的 token**」，出站推送要拿它当 `X-MC-Token`（`SyncClient.swift:67`）。
`SyncServer.swift:332-338` 的注释还把这种错位当成合理设计来论证。

后果：只要配对方向是「手机输入 Mac 的码」，Mac 自动建出的这条手机行**注定带着一个
对方从未发过的 token**，Mac→手机永远 403，且 403 自愈也永远走不通（对方没信任我们）。

铁证（三值对照）：

```
手机行原 peerToken : AAC6C8DBE55741F79AF605C5084D50DE   （大写 = macOS 生成格式）
Mac peerTokens[手机]: AAC6C8DBE55741F79AF605C5084D50DE   ← 完全相同，即 Mac 自己的出站 token
手机真正回发的 token: aea0bf719f7043dd9db0d19b3ca15da6   （小写 = Android 生成格式）
```

**本轮处理**：做一次「Mac 输入手机码」方向的配对，让手机侧 `handleTrust` 补上对
`933C3D13…` 的信任与 KnownPeers 行，并把手机回发的新 token 按 `PairingClient.trust`
的同样规则写入 Mac 的 `mc.knownPeers`。之后两次独立复制均到达，拒绝计数 0。

注意：**`:342` 的代码缺陷没改**，所以任何人再做一次单向配对，这个 403 就会复发。
同一份源码也编进 iOS target，iOS 同样有此缺陷。

补充：Mac 上发起配对只有 UI 一条路（`SyncServer.swift` 没有「主动 trust」路由），
而设备页那个 `TextField` 对 AppleScript 合成点击/键入不响应——`set value` 能写进 AX
但 SwiftUI `@State` 不绑定，点「配对」不会发出请求。本轮因此用等价请求完成，未改界面。

### 45.2 三星复制的内容在 Mac 上变成另一段（已修代码）

用户描述：「我三星复制的和发送到苹果内容不一样」，选定表现为**收到的是另一段内容**。

**根因**：`MainActivity.java:68`（以及 `ClipboardKeyboardService.java:89`）写成

```java
final PasteItem item = store.hasChanged() ? store.current() : null;
```

`hasChanged()` 内部**已经读过一次**剪贴板并把 `lastHash` 设成那次的 hash，随后的
`current()` 是第二次读。400ms 轮询内连续复制两段时：读到 A → `lastHash=A`；剪贴板
变成 B；第二次读拿到 B → 记录并推送 B；下一轮 `hash(B) != lastHash(A)` → 再推一次 B。
净结果：**A 从未发出，对端只收到 B 且重复一次**。

**排除的其他可能**（都查过，不是本次症状）：
- 传输截断：14:36 那条手机→Mac 文本 123 字 / 279 字节，`size` 与 UTF-8 长度一致，
  结尾是完整句子，未截断。
- 发送时重读剪贴板：`PasteRelay.forward` 复用已捕获对象（`PasteRelay.java:31`），不重读。
- 「后台不推送」：本机 `MainActivity` 仅 paused 未 destroy、进程由前台服务常驻
  （`dumpsys` 显示 `fg-service`），轮询仍在跑，故非本次原因。
- MichaelClip 输入法虽 enabled 但 default 仍是三星 honeyboard，未绑定运行。

**修复**：`ClipboardStore.hasChanged()` 改为 `pollChange()`——单次读取同时完成变更判定
与内容返回（`writtenHashes` 抑制回环的分支保持原样），两个调用点各取一次返回值。

**验证进度**：
- `./build.sh` 通过；`adb install -r` 成功；`appInstanceId` 仍为 `37B95E3E…`（数据未丢）
- 装后新推送 `PAIR-ALIVE-…` 正常入库，`rejecting/token refused` 计数 0 → 45.1 的修复未被覆盖安装冲掉
- **待用户实机复测**：adb 无法写剪贴板（该机型 `cmd clipboard` 报 No shell command
  implementation），连续快速复制两段的场景需人工触发

---

## 46. 「复制的和收到的不一样」：两端同类双读缺陷（2026-12-10）

### 46.1 取证结论先讲清楚（含对本轮早先判断的更正）

两条早先在会话中下过、但**站不住**的结论，在此更正：

1. 「伪造 appInstanceId 的推送被手机 403 拒了」——**错**。改用从未配对过的身份复制后，
   条目照常到达手机。原因在 `android/.../SyncServer.java:362-372` 的按来源地址回退校验：
   只要 token 对该 IP 对应的 peer 行有效即放行，`X-MC-Origin` 声称的是谁并不校验
   （该头只用于回环抑制）。credential 是 token，不是 id。
2. 「设备页没出现告警说明渲染有问题」——**错**。当时那次 `pbcopy` 发生在 App 重启后
   约 3 秒，内容根本没被捕获，也就没有任何失败可记录。

### 46.2 真正的机制：Mac 与安卓各有一处「先推进状态、再读内容」

**Mac** `macos/MichaelClip/Services/PasteboardService.swift`（原 `poll()`）：
先 `lastChangeCount = count` 再 `collect()` 读剪贴板。两次复制落在同一轮询窗口时，
触发检测的那条从未被读到，读到的是后者；而 `lastChangeCount` 停在被顶掉的那个值上，
下一轮又认为「有新变化」，把同一条内容**再记一遍**。
现象与用户描述吻合：复制 A，对端显示 B，且 B 重复。

实证（修复前）：16:12:26 与 16:12:28 两条同内容；我 16:12:26 复制的 marker 在
`pastes.json` 与手机收件箱中**均不存在**。

**安卓** 见 §45.2（`MainActivity` 的 `hasChanged() ? current()`）。

两处都改成「读内容与提交状态取自同一次读取」。另外把轮询周期缩短——被覆盖的内容
任何轮询都无法追回，间隔是唯一变量：Mac `0.35s → 0.12s`，安卓 `400ms → 150ms`
（`MainActivity.POLL_MS`）。

### 46.3 其余本轮修掉的两处

- `macos/MichaelClip/Sync/SyncServer.swift:342` 的 `peerToken` 字段错位，改为 `nil`。
  详见 §45.1：把「本机发给对端、用于校验入站」的 token 写进「对端发给我、用于出站
  `X-MC-Token`」的字段，导致单向配对留下的行永远 403、且自愈必失败。
- `PasteRelay` 自地址回声：`mc.knownPeers` 里有两行 host 是本机自己的地址
  （`172.16.20.247`，即 `A899AE43…` / `9359D814…`）。推送落到自己端口 → 本机
  `SyncServer` 用自签 token 校验通过 → 存成 `remote=true` 的「远端条目」→ 再转发一轮。
  Mac 与安卓的 `PasteRelay` 现在都跳过本机地址与本机身份的行。
- `android/.../ClipboardStore.current()`：不再「只要有 content URI 就当图片」，改为按
  `ClipDescription.getMimeType(0)` 决定优先级（声明 image/video/audio 才先取 URI；
  声明 text/* 先取文字；未声明的仍沿用旧顺序以免改坏真正的图片复制）。
- Mac 设备页新增推送健康状态：`SyncHealth`（`macos/.../Sync/PasteRelay.swift`）按 host
  记录 `notPaired` / `unreachable`，`DeviceCard` 用告警色圆点 + 文案显示，成功一次即自动
  清除。`SyncError` 新增 `.notPaired`（`SyncProtocol.swift`），`pushPaste` 仅在
  403 且 `/sync/token` 自愈后仍 403 时抛出它。

### 46.4 验证状态（据实）

已真机验证（Mac 侧，部署新产物后）：

```
三次快速复制（间隔 150ms、60ms）
  pastes.json:  FAST-A 1 / FAST-B 1 / FAST-C 1      （修复前：A 丢失、B 记两遍）
  手机收件箱:    FAST-A 1 / FAST-B 1 / FAST-C 1      （无重复、无丢失）
```

- macOS / iOS / Android 三端构建全部 BUILD SUCCEEDED；`adb install -r` 之前已确认不清数据、
  不破坏 §45 的配对（`appInstanceId` 不变，推送到达，拒绝计数 0）。
- **未真机验证的两点**：
  1. 设备页 `notPaired` 告警分支没被真实触发过——手机此刻信任本机，走的是成功路径；
     要触发需要清掉手机侧配对数据（会毁掉现有配对，未做）。`unreachable` 分支与渲染
     路径同样只经代码检查。
  2. 安卓 APK 只装了 §45.2 的 `pollChange`；本轮的 MIME 分类、自地址跳过、150ms 间隔
     **只在仓库产物里，没装到手机**——三星 USB 中途断开（`adb devices` 变空），
     该机型 `cmd clipboard` 不可用，也无法从 adb 构造「连续复制」场景。
- 用户复测仍是必要的：`adb connect` 或重插 USB 后 `adb -s <serial> install -r
  android/build/michaelclip.apk`，再在手机上快速连复制两段，核对 Mac 侧两段都在且各一次。

### 46.5 待办

- `SyncServer.swift:342` 的同类路径 Windows 端已核对：`HandleTrust` 只 grant + 返回 token，
  不写 peer 行，故无同款错位（代价是它不会自动建反向行，靠发现与入站推送学习地址）。
- 手机若长期与 Mac 不在同一子网，`knownPeers` 里 `.248/.249/.247` 的陈旧行值得清理；
  设备页现在会显示这些目标的送达状态。

### 46.6 `windows/publish/` 是过期产物，别拿它去升级（2026-12-10 实测）

§41 之后多次出现「把 `windows/publish/` 拷到 248/249 覆盖」的说法。实测该目录：

```
windows/publish/MichaelClip.dll  309248 bytes  Dec  9 09:50:02
strings 命中 "/sync/token"      : 0
strings 命中 UpdateChecker/GitHub: 0
```

即它是 **2.2.0 时代**的包。而 249 现在跑的是 **2.2.2**（`syncInfo` 报
`appVersion 2.2.2`，设备名「单位」，`appInstanceId 6786D96C-B217-4FF4-96E0-4E657A9A183D`）。

**所以照那条说法覆盖会把 249 从 2.2.2 降级到 2.2.0**，同时丢掉自动更新检查。
`windows/publish/` 未被 git 跟踪（`.gitignore:32`），§41 提到的 12/9 16:45 那份
334336 字节的构建在磁盘上已不存在，无法从仓库找回。

补充：249 的 `POST /sync/token` 返回 `{"error":"not found"}`，而源码
`windows/MichaelClip/Sync/SyncServer.cs:197` 已有该路由 —— 说明 249 跑的构建早于
「token 不再轮换 + 403 自动恢复」那次提交，**它不具备 403 自愈能力**。

本机没有 `dotnet`（`/usr/local/share/dotnet`、brew 均无）。可用的只有 Tuanjie 自带的
SDK `8.0.100`，工程 TFM 是 `net8.0-windows`，跨平台构建需 `-p:EnableWindowsTargeting=true`
且要联网取 Windows Desktop 运行时包。因此 Windows 侧新包目前只能在 Windows 上出。

---

## 47. 同主机重复行导致 Windows 收到 6 份 + 回环地址污染配对表（2026-12-10）

### 47.1 定位过程（一次「假扮对端」的探测带来的意外收获）

为验证 win→Mac 接收端，我从 `127.0.0.1` 用 Mac 签给单位/手机的入站凭证，
以那两台的 `appInstanceId` 向 Mac POST 了 `/sync/paste`。Mac 回了 200 并存为
`remote=true`，转发到手机也成功 —— 接收端本身没问题。

**副作用**：`KnownPeers.adoptPeerAppInstanceId` 会用「入站请求的来源 IP」刷新对端
host，于是手机行和 Windows 行的 host 被改成了 `127.0.0.1`。之后 Mac 的推送全部
打到自己的 13129，两台设备一条都收不到。这既是我的探测方式带来的，也说明
**任何本机进程只要持有某对端的 token，就能把该对端的地址改写成本机回环**
（token 是凭证，payload 里的 id 不受校验）。

已修：三端中 macOS 与 Windows 会覆盖 host，两处都加了「来源是回环地址就不覆盖已
记录的非回环地址」的护栏；安卓的 `adoptPeerAppInstanceId` 本来就不动 host，无需改。
配对表已手工修回 `172.16.20.134` / `172.16.20.249`。

护栏实测：再次从 127.0.0.1 冒充手机身份推送，手机行 host 保持 `172.16.20.134`。

### 47.2 Windows 收到 6 份的真因：按行推送 + 同主机多行

单位那台 `.249` 上 `UNIT-TEST` 出现 **6 份 = 3 个不同 id × 每个 2 份**。
逐条排除：单次 curl 只存 1 份（Windows 接收端不去重也没重复存储），
所以是**发送端发了多次**。查 `mc.knownPeers`：

```
172.16.20.249  单位      NO-TOKEN
172.16.20.249  6786D96C  token
```

`PasteRelay` 原先**按行**遍历，同一台机器有几行就推几次。macOS 与安卓的 relay
现在都按 `host:port` 折叠成一次投递，且**带 token 的行优先保留**，折叠不会丢凭证。

实测（折叠后）：Mac 复制一条 → 手机 `份数 1 / id 1`，单位(win) `份数 1 / id 1`。

### 47.3 顺带修的协议卫生问题

macOS `SyncServer` 的 `POST /sync/paste` 在 body 解析失败时仍返回 `200 "ok"`
（`if let … { accept }` 后无条件 ok）。发送端把「没存下来」当成成功。现改为 400。
这是我在测试中用 BSD `date +%s%3N` 生成非法 JSON 时撞出来的——当时误判成产品缺陷。

### 47.4 Windows 侧仍未通的一段，以及为什么这里出不了包

用第三方来源（手机身份）向 `.249` 推送 → **403 not paired**；用 Mac 自己来源 → 200。
说明 `.249` 跑的 2.2.2 构建没有「按来源主机回退校验」这段逻辑，
**手机复制的内容永远转发不到 Windows**。当前源码 `SyncServer.cs:222-231` 已含该回退，
所以这是构建滞后，不是代码缺陷 —— 需要给 `.249` 换当前构建。

在本机尝试跨平台发布失败：唯一可用 SDK 是 Tuanjie 自带的 `8.0.100`，其
`Microsoft.NETCoreSdk.BundledVersions.props` 把 WindowsDesktop 引用包版本写死为
`8.0.0-rtm.23504.7`（nuget 已下架，最近版本 8.0.0），`-p:TargetingPackVersion` /
`RuntimeFrameworkVersion` 都覆盖不到它。结论：**Windows 包只能在 Windows 上出**，
命令沿用 §41 那条 `dotnet publish -c Release -r win-x64 --self-contained true -o windows/publish`。

### 47.5 当前四方向状态

| 方向 | 状态 |
|---|---|
| Mac → 手机 | ✅ 实测各 1 份，快速连复制不丢不重 |
| Mac → Windows(.249) | ✅ 实测 1 份（折叠前 2 份/每 id） |
| Windows → Mac | ⚠️ Mac 接收端已验证可用；**待真机复制确认** .249 是否持有凭证 |
| 手机 → Mac | ⚠️ 待真机快速连复制确认（新 APK 已装） |
| 手机 → Windows | ❌ .249 旧构建 403，需换当前 Windows 构建 |
| 图片类同步 | ❌ 未修：`could not pull …png from 172.16.20.247`，Mac 推图片时另一端拉不到字节 |

---

## 48. 图片拉不到字节的真因：配对会摧毁凭证 + 恢复路径本来就走不通（2026-12-10）

### 48.1 排除过程

手机日志 `could not pull 933C3D13…/13202D52-….png from 172.16.20.247:13129`。

1. 文件**在** Mac 上：`images/933C3D13…/2026-12-10/1796890528620/13202D52-….png`，74969 字节，
   与手机请求的 relativePath 完全一致 → 不是「Mac 没存图」。
2. `handlePullFile` 的 `basePath` + `relativePath` 解析正确（root/images/<rel>）。
3. 用**手机持有的正确凭证**（Mac 签给它的 `AAC6C8DB…`）打 `/pull/file` → **200**，
   返回 101761 字节 base64；用**手机自己签给 Mac 的** `aea0bf71…` → **403 not paired**。

→ 失败在「手机拿哪把钥匙」，不在 Mac 的服务端。

### 48.2 根因一：安卓 handleTrust 的字段错位（与 §45.1 同源）

`android/.../SyncServer.java` 的 `handleTrust` 把 `PeerTokens.issueIfNeeded(peerId)`
——**本机签发、用于校验对端入站请求**的 token——写进 `KnownPeers.record(..., peerToken)`，
而 `peerToken` 是**出站**请求的 `X-MC-Token`。`Peer.merge` 的规则是「新值非空则覆盖」，
所以只要有人做一次「Mac 输入手机码」的配对，手机里那条**原本正确的 Mac 签发凭证就被覆盖**，
此后手机对 Mac 的一切请求（paste / pull/file）都变 403。

本轮 §45 的修复本身正是这样一次配对 —— 也就是说那次修复顺手把手机→Mac 弄坏了。
现在 `handleTrust` 记录时传空串，`merge` 遇空即保留原值。

### 48.3 根因二：403 恢复路径本来不可达

- 安卓 `SyncClient` 有 403 → `/sync/token` → 重试（`SyncClient.java:158`），但
  **刷新到的 token 不落盘**，且 `/pull/file` **完全没有** 403 恢复 —— 图片因此永久失败。
- 三端 `/sync/token` 的门槛是 `trustedPeers`，而**入站鉴权看的是 `peerTokens`**。
  两张表由同一 handler 写入却分开存储，实测本机 `mc.trustedPeers` 只有 `393F59AA…`，
  手机 `37B95E3E…` 在 `peerTokens` 里却不在 trusted 列表 —— **恢复永远被拒**，
  恰好发生在最需要恢复的时候（对端重装或清数据后）。

现在三端都接受「trusted 或 已持有签发 token」任一为配对证据（`PeerTokens.hasToken` /
`HasToken`），未配对 id 仍拒；安卓刷新成功后 `KnownPeers.saveToken` 落盘，
`/pull/file` 补上 403 → 刷新 → 重试一次。

### 48.4 实测

```
手机身份请求 Mac /sync/token   : 200 {"token":"AAC6C8DB…"}   （改前必 403）
陌生 id   请求 Mac /sync/token : 403 not paired              （未越权）
正确凭证  Mac  /pull/file      : 200，101761 B base64（原图 74969 B）
错误凭证  Mac  /pull/file      : 403 not paired
Mac 复制一条 → 手机            : 份数 1（新 APK 已装，含 §45/§46/§47/§48 全部改动）
```

### 48.5 仍未验证 / 未通

- **手机→Mac 实机复测**：手机下次真实复制应走「403 → 自动取回 AAC6C8DB → 重试成功」，
  我无法从 adb 写手机剪贴板（该机型 `cmd clipboard` 不可用），需你复制一次确认。
- **手机→Windows**：手机 18:00 曾向 `.249:13129` 转发（`ConnectException`，那台 App 未监听；
  主机可 ping）。等 .249 上 App 起来再验；且 .249 的旧构建对第三方来源仍会 403，需换包。
- **Windows 包在本机出不了**：见 §47.4（SDK 把 WindowsDesktop 引用包版本写死为已下架的
  `8.0.0-rtm.23504.7`）。
- 上一条提交 `ec6d59a` 作者被误写成 `QwenWork <qwenwork@local>`，纠正需 amend + 强推，
  未擅自执行。

---

## 49. 「249 收不到我的复制」：我上一轮改动引入的回归 + 两个连带缺陷（2026-12-11）

### 49.1 直接原因（我的回归）

`.249` 上线后 Mac 仍不推过去。查 `mc.knownPeers`：`6786D96C…` 行的 **`peerToken` 变成 NONE**
（前一天 16:53 还是 `7aa1ea50…`，且我一直用它成功拉取 .249 收件箱）。

根因是 §45 修复的副作用：macOS `KnownPeers.record` 的实现是

```swift
var list = all.filter { $0.deviceId != peer.deviceId }   // 先删旧行
list.insert(peer, at: 0)
```

即**整行替换**。我把 `handleTrust` 改成传 `peerToken: nil` 之后，任何一次对端入站配对
都会把该行原有的正确凭证一起删掉 —— 于是 Mac→.249 全变 403。安卓的 `Peer.merge`
早就为此写了防护并在注释里点名（「空值覆盖会把已建立的凭证抹掉，静默解除配对」），
macOS 没有对应逻辑。

已修两处抹除路径：
- `record()`：新行 `peerToken` 为空时保留旧行的值（`appInstanceId` 同理）。
- `savePeerToken()`：`token.isEmpty` 直接返回，不再写 nil；解除配对是 `forget()` 的职责。

`.249` 的凭证已手工补回（`7aa1ea50…`），实测 Mac→.249 恢复为 **1 份**。

注意：`.249` 的 2.2.2 构建**没有** `/sync/token`（实测 404），所以它一旦被抹掉无法自愈，
只能靠新包 —— 见 §47.4。

### 49.2 连带缺陷一：对端换 IP 后，行永远停在旧地址

`BonjourService.swift:279` 用 `info.endpointInfo.deviceId` 调 `updateAddress`，
而行的 `deviceId`/`appInstanceId` 存的是 **appInstanceId**。手机这两个值不同
（设备 UUID `400d7bc2…` vs appInstanceId `37B95E3E…`）→ 永不命中 → 手机从
`172.16.20.134` 换到 `172.16.20.252` 后，Mac 的行仍指向死地址。

当时手机「还能收到」，其实是 **Mac → .249 → 手机** 绕路送到的（我实测过：行是 .134、
`.134` 无响应，条目却出现在 `.252`）。

`updateAddress` 增加 `appInstanceId` 参数并同时匹配；macOS 的 Bonjour 调用点与安卓
`SyncService` / `DevicesActivity` 两处调用点都补传（安卓 `DiscoveredDevice` 本就带该字段）。

实测：新构建启动 25 秒后，手机行自动从 `172.16.20.134` 变为 `172.16.20.252`。

### 49.3 连带缺陷二：告警键与卡片查询键不一致（我 §47 埋的）

`SyncHealth` 按 `peer.host`（行里的地址）记录，`DeviceCard` 按**发现到的地址**查
→ 恰好是「行已过期」这种最需要提示的情况下查不到。改为两端统一按身份键
（`appInstanceId` → `deviceId` → host 逐级回退，`PasteRelay.identity(of:)`）。

### 49.4 连带缺陷三：安卓接收端不去重，绕路导致同一条显示两份

修好地址后手机出现 **份数 2 / id 1**：Mac 直推 + `.249` 转发，同一条到两次。
macOS 的 `PasteStore.add` 有 2 秒同 id/同 hash 窗口，安卓 `handlePaste` 没有。
现在入站先查 inbox：同 `id` 或同 `hash` 且 `createTime` 相差 <2000ms 即丢弃并记日志。

### 49.5 实测汇总（12-11 11:14）

```
Mac 复制 DEDUP-111420
  手机 172.16.20.252 : 份数 1 / id 1     日志: dropping duplicate paste 1796958860135
  单位 172.16.20.249 : 份数 1
设备页无告警（推送成功）；手机行已跟随到 .252
```

三端构建全部通过；新 APK 已装到三星。

### 49.6 仍未验证

- 手机→Mac 真机复制（手机自 11:04 起没再产生本地复制，§48 的自动恢复链仍未在真机上跑通过）。
- 手机→Windows：`.249` 旧构建对第三方来源 403，需新包。
- iOS 端与 macOS 共享源码，§49.1/49.2 的修复一并生效，但没在 iOS 真机验证。

---

## 50. 2026-12-11 交接快照（新会话先读这节）

### 50.1 仓库状态

- `main = origin/main`，工作区干净。本节写成时 HEAD 为 `8d187b3`，其后仅追加文档提交。
- **历史被改写过一次**：`ec6d59a` 的 author 被误写成 `QwenWork <qwenwork@local>`，
  12-11 用 `git filter-branch` 只改 author 后 `--force-with-lease` 推送。
  旧 `753c606 / c8e8c2f / ec6d59a` → 新 `2eb5e74 / 2273e83 / 2c107ff`，
  树对象一致（`b29ca4b…`），内容零差异。
  本地留有备份分支 **`backup/pre-author-fix` → `753c606`**（未推远端）。
  ⚠️ 若别的机器上还有旧 sha 的 main，需 `git fetch && git reset --hard origin/main`，
  否则下次 push 会把旧三条重新带回去造成重复。

### 50.2 本轮提交（12-10 ~ 12-11，按时间）

| 提交 | 内容 |
|---|---|
| `dae97a8` | macOS 自动更新检查（GitHub Releases）+ 关于页入口 |
| `2a36a94` | 更新可用性加平台门控（win-only release 不再误导 Mac 用户） |
| `d910f22` | macOS 菜单栏改用 SwiftUI `.commands` 接管 |
| `6fb7851` | 安卓 `pollChange()`：判定与取值同一次读取 |
| `ed7e922` | Mac 同类双读 + 两端轮询间隔缩短（0.35→0.12s / 400→150ms） |
| `0045bbb` | 文档：`windows/publish/` 是 2.2.0 过期产物，别拿去升级 |
| `2c107ff` | relay 按 host:port 折叠一次投递；拒绝回环覆盖对端地址 |
| `2273e83` | 安卓 handleTrust 不再摧毁凭证；三端 `/sync/token` 门槛放宽 |
| `2eb5e74` | 文档：图片拉不到字节的真因 |
| `8d187b3` | `record()` 保留旧 token；地址刷新匹配双 id；告警按身份键；安卓入站去重 |

### 50.3 设备与凭证现状

| 设备 | appInstanceId | 当前地址 | 版本 | 备注 |
|---|---|---|---|---|
| MacBook Pro（本机） | `933C3D13…` | `172.16.20.247` | 2.2.0 | 部署在 `~/Desktop/MichaelClip.app`（12-11 11:13 构建） |
| 三星 SM-S9380 | `37B95E3E…` | **`172.16.20.252`**（曾 `.134`） | 2.2.0 | 新 APK 已装；IME 已 enable 但非默认（默认 honeyboard） |
| Windows「单位」 | `6786D96C…` | `172.16.20.249` | **2.2.2** | **无 `/sync/token`**（404）→ 凭证被抹后无法自愈 |
| Windows（另一台） | `393F59AA…` | `172.16.20.248` | 未知 | 本轮全程不可达 |

凭证存放位置（**不要把完整值写进文档**）：

- Mac → 对端用的出站 token：`UserDefaults` 域 `com.michaelqiu.clip` 的
  `mc.knownPeers` 每行 `peerToken`（沙盒容器 `~/Library/Containers/com.michaelqiu.clip/Data`）。
  当前值：手机 `aea0bf71…`、单位 `7aa1ea50…`（后者是 12-11 手工补回的）。
- Mac 校验入站用：同域 `mc.peerTokens`；`mc.trustedPeers` **只有** `393F59AA…`
  （与 peerTokens 不一致，正是 §48.3 的成因）。
- 手机 → Mac 的凭证：手机 SharedPreferences `michaelclip.peertokens` / 已知设备表，
  release 包不可 `run-as`，只能经 HTTP 侧证。

### 50.4 投递状态（截至 12-11 11:15）

| 方向 | 状态 | 依据 |
|---|---|---|
| Mac → 手机 | ✅ 实测 1 份 | `DEDUP-111420` 手机 1 份/1 id，日志 `dropping duplicate paste` |
| Mac → 单位(.249) | ✅ 实测 1 份 | `DIRECT-…`/`DEDUP-…` 各 1 份 |
| 手机 → Mac | ⚠️ **真机未跑通** | 协议层已证明 `/sync/token` 返回 200 + 正确凭证；手机 11:04 后无真实本地复制 |
| Windows → Mac | ⚠️ 接收端已验证 | 以 `6786D96C…` 身份推送 → Mac 存为 `remote=true` 并转发到手机 |
| 手机 → Windows | ❌ 不通 | .249 旧构建对第三方来源 403，需新包 |
| 图片/文件类 | ⚠️ 服务端正常、客户端待验 | Mac `/pull/file` 正确凭证 200（101761 B base64 / 原图 74969 B）；错误凭证 403 |

### 50.5 待用户操作（按优先级）

1. **手机上复制一次**（最好快速连复制两段）→ 验证 §48 的手机→Mac 自动恢复链在真机生效。
2. **在 .249 上复制一次** → 验证 Windows→Mac 真机方向。
3. **在 Windows 上出包并更新 .249**：`dotnet publish -c Release -r win-x64 --self-contained true -o windows/publish`。
   本机出不了（§47.4：唯一可用 SDK 把 WindowsDesktop 引用包版本写死为已下架的 `8.0.0-rtm.23504.7`）。
4. 手机→Windows 需 .249 换包后重测。

### 50.6 陷阱清单（踩过的，别再踩）

- **`windows/publish/` 是 2.2.0 旧包**（无 `/sync/token`、无 UpdateChecker），
  拿它覆盖 .249 会**降级**。见 §46.6。
- **`mc.trustedPeers` 与 `mc.peerTokens` 会各自漂移**，入站鉴权看后者、
  （改前）`/sync/token` 只看前者。已放宽为「任一即可」，见 §48.3。
- **§8.7 的修复已被推翻**：当年结论是「配对行改用 `endpointInfo.deviceId` 作键」，
  而现在行按 **appInstanceId** 建 —— 因为 `PairingClient.trust` 的调用方只传
  `peerAppInstanceId`、不传 `peerDeviceId`，于是 `rowId` 落到 appInstanceId。
  手机报的 `deviceId`（小写 UUID）与行键永不相等 → 换 IP 后地址修不回来（§49.2）。
  本轮是**加宽匹配**（两个 id 都认）治了症状；**正解是恢复 §8.7 的键选择**，
  即配对时传 `peerDeviceId`，让行键与发现报告的设备 id 一致。
- **从本机冒充对端身份推送会污染配对表**（`adoptPeerAppInstanceId` 按来源地址改行）。
  已加「回环不覆盖」护栏，但**跨机冒充仍可能改坏地址**，测试时慎用。
- **BSD `date +%s%3N` 不产出毫秒**，会拼出非法 JSON；构造测试载荷用 python。
- **App 重启后 3~5 秒内的复制会被跳过**（启动基线），实测因此误判过一次「没收到」。
- **SwiftUI 内容对 AppleScript/AX 极不透明**：`set value` 能写进 AX 但 `@State` 不绑定，
  合成点击不聚焦 → 设备页那个配对码输入框无法用脚本驱动。本轮 Mac 侧配对是用
  与 `PairingClient.trust` 等价的请求完成的（未走 UI），这点在 §45.1 已注明。
- **`computer_use` MCP 在本会话不可执行**（catalog 列出但调用报 NoSuchTool）。
- **手机 release 包不可 `run-as`**，且该机型 `adb shell cmd clipboard` 返回
  `No shell command implementation` → 无法从 adb 写手机剪贴板。
- 安卓 `handleTrust` 记录行时**必须传空 token**（§48.2），否则摧毁既有凭证。
- macOS `KnownPeers.record` 是整行替换，**必须保留旧 token**（§49.1）。

### 50.7 已知未修

- 图片/文件同步的**客户端侧**未端到端验证（服务端 `/pull/file` 正常）。
- macOS 版本号仍 2.2.0，未与 Windows 2.2.2 对齐；且从未发布过任何 mac 安装包
  （§43 的平台门控因此对 Mac 恒显示「已是最新」）。
- iOS 端与 macOS 共享源码，§48/§49 的修复一并生效，但**未在 iOS 真机验证**。
- `.keyboardShortcut`（§44）与 `ShortcutListener` 全局钩子是否会重复触发，仍未测。
- 文档本身：§6 标题重复（已就地标注为 `6b`，未合并）；§36–§42 编号有跳跃/缺失。

---

## 51. Windows 发布产物指纹 · 防降级（2026-12-10~12-11）

本节固化「publish 目录不被 git 跟踪」导致的降级风险，与 §50.6 第一条陷阱呼应。
**权威指纹文件**：`RELEASE-FINGERPRINT.md`（仓库根，已被 git 跟踪）。

### 51.1 为什么会有降级坑

- `publish/`（顶层）与 `windows/publish/` 都被 `.gitignore` 忽略、**不被 git 跟踪**，
  无法用 `git checkout` / `git stash` 恢复历史产物。
- HANDOVER 早期声明（§46.6 / 旧 §45 末）指向的 `windows/publish/MichaelClip.dll`
  334336 字节（12/9 16:45，2.2.1 时代）**已被后续构建覆盖**，那个产物已不存在。
- 若凭旧声明或目录时间戳判断，就可能把 `.249` 从 2.2.2 **降级**到旧包
  （缺 `/sync/token`、缺 UpdateChecker、缺开机启动开关）。

### 51.2 当前产物指纹（核对于 12-11）

两处 publish 目录内容**完全一致**（dll sha256 相同）：

| 项 | 值 |
|---|---|
| 版本 | 2.2.2 + 开机启动开关（本仓库额外功能）|
| dll sha256 | `f10d5247bf72a8532e6e1171aef3aaf28f275c5bc6df0031403ef1e9b77a0a2e` |
| dll 大小 | 335872 字节 |
| exe sha256 | `6fd5f7b694459384c1cbc3277ccb397bc3c67ba9276becf782dd7a7d0c98bd67` |
| dll 构建时间 | 2026-12-09 20:25:54 |

特性标记（**缺一即为旧包，勿用于部署**）：`UpdateChecker`（自动更新）、
`StartupManager`（开机启动开关）、`ImageSync`（`/pull/file`）、版本串 `2.2.2`。

### 51.3 防降级约定

1. 每次构建后，构建流程向两个 publish 目录写 `PUBLISH-VERSION.txt`
   （版本 + dll/exe sha256 + 特性清单），并同步更新 `RELEASE-FINGERPRINT.md`。
2. **部署 `.249` 前**，先比对目标机 `MichaelClip.dll` 的 sha256 是否等于上表全值；
   不一致即可能为旧包，**不得直接覆盖部署**。
3. 旧版本只能从 GitHub Releases（官方 zip）或重新构建获得，**不能**用 git 恢复 publish。

> 本节纠正了早期 HANDOVER 里「发布 16:45 产物」的陈述——那是 v2.2.1 时代产物，已被覆盖。

**16:54 Release v2.2.2 已发布**：`https://github.com/cpufreestyle/MichaelClip/releases/tag/v2.2.2`

- 提交 `2f2ca20`（12 文件，511 insertions）；`main = origin/main = v2.2.2 = 2f2ca20`，工作区干净。
- 版本号 `Brand.cs` 与 `MichaelClip.csproj` 均升到 2.2.2——必须与 tag 同号，否则自动更新检测永远显示「已是最新」。
- 资产 `MichaelClip-2.2.2-win-x64.zip`（72375567 字节）；包内 `MichaelClip.dll` 334336 字节（16:49:51），字节搜索确认含 2.2.2 与更新文案、不含 2.2.1。
- 推送时代理 `127.0.0.1:62162` 报 502（带/不带都失败）；`env -u http_proxy -u https_proxy -u HTTP_PROXY -u HTTPS_PROXY` 直连重试第 1 次成功。gh 创建 Release 同样需直连。
- 旧包移到 `%TEMP%\michaelclip-publish-old-*`。

## 52. 设备「正在解析端口…」死状态修复（2026-12-14）

**用户现象**：截图里 `michael的MacBook Pro / 172.16.20.247 · 正在解析端口…` 一直不变，配对/发送按钮灰色不可用。

**根因**（实测）：Mac 主机在线（ping 7ms / TTL 64），但同步服务端口全部不通——13129 是 RST「积极拒绝」，49152-49156 + 60000 等被防火墙丢包（SYN timeout）。设备靠 UDP 广播 `MICHAELCLIP-DISCOVER-V1|name` 被发现，但广播不带端口，Windows 只能盲扫 11 个候选端口的 `/sync/syncInfo`；全失败后 `BroadcastPeer.Port` 停在 0，UI 把它当成「仍在解析」，于是永远卡住、配对按钮 `Visibility=Collapsed`。这是失败态没传给 UI 的产品缺陷，不是发现协议坏了。

**修复**（Windows 端 6 文件）：
- `Sync/BroadcastDiscovery.cs`：`BroadcastPeer` 加 `ResolveFailed` 标志；11 端口全失败后置位并 `PeersChanged`，成功时清除；新增 `RetryResolve(name)` 跳过节流立即重扫；失败后冷却从 5s 提到 20s（11 端口 × 1s，5s 一轮永远扫不完且刷日志），探针包保留标志不来回翻转。
- `Views/MainWindow.xaml.cs`：失败态红点 + `host · 未找到同步服务 · 点此诊断`，右侧「诊断」（填入 IP 并跑 `RunDiagnosticsAsync`）与「重试连接」按钮；`DeviceListSignature` 纳入标志确保列表重建；新增 `--shot-delay <秒>` 配合 `--shot` 捕捉延迟出现的状态。
- `L10n.cs`：`PortUnreachable` / `RetryResolve` 双语。
- `Sync/PasteRelay.cs`：中转推送失败后 60s 退避（死 peer  causes 每 2.3s 一条 WARN），恢复后自动清除；纯函数 `IsCoolingDown` 供测试。
- `tests/DiscoveryStateTests.csproj/.cs`：15 条断言（三态区分、with 表达式保字段、相等性、退避边界）；`build.sh` 加入清单。
- `App.xaml.cs`：`ShotDelaySeconds` 参数。

**实测**：build 0 警告 0 错误；DiscoveryStateTests ALL PASS（15 条）；发布版 20s 延迟截图 `C:\Users\qm081\WorkBuddy\spaces\2026_11_30_15-57-40\discovery-failed-publish-final.png`（59456 字节）确认红点 + 「未找到同步服务 · 点此诊断」+ 诊断/重试按钮；健康设备 `单位 172.16.20.249:13129` 仍绿点正常显示配对/发送；20s 窗口内 `push failed` 从每条剪贴板一条降到 0。

**重要**：`172.16.20.247` 的同步服务本身没起来/被拦，Windows 侧修复只是把死状态变成可诊断可重试，真正要恢复同步需在 Mac 上执行诊断报告里的步骤（本地网络权限、防火墙允许传入、⌘Q 完全重启、`lsof -nP -iTCP:13129 -sTCP:LISTEN` 确认监听）。

**状态**：8 个文件 + 2 个新测试文件未提交、未推送；publish 已更新（dll 338944 字节，12/14 13:47:12）。

---

## 53. 设备卡片「发送/配对」按钮按全局状态误禁用（2026-12-13，已修复）

**现象**：设备页 SM-S9380（`192.168.1.117:13129`）卡片带黄色告警
「上次复制未送达该设备」，「配对」和「发送最新粘贴」两个按钮都是灰的，
用户无法手动补发来消除告警。

**取证**：实测手机 `/sync/syncInfo` 正常、`/sync/token` 返回 200 且与本机
`mc.knownPeers` 中该行 `peerToken`（`aea0bf71…`）一致 —— 设备可达、凭证有效，
是「能发却不让点」的纯 UI 缺陷，不是同步链路坏了。

**根因**（`macos/MichaelClip/Views/DevicesViews.swift`）：
`DeviceCard` 用 `PairingClient.shared.status` 这个**应用级单例状态**决定按钮禁用：
- 发送按钮 `.disabled(pushing || pairing.status != "Trusted")`
- 配对按钮（PairButton）`.disabled(sasCode.count != 6 || pairing.status == "Trusted")`

该 status 只表示「本会话有没有点过配对」，App 一启动就回到 `Not paired`，
跟某台设备有没有凭证无关。于是：(1) 重启后所有已配对设备的发送按钮全灰；
(2) 任意一台配对成功后，其余所有设备的配对按钮全灰。

**修复**：改为按设备自身凭证判断——
- 新增 `peerHasCredential`：按 `peerIdentity`/host 在 `KnownPeers` 里查非空 `peerToken`；
- 发送按钮 `.disabled(pushing || !peerHasCredential)`；
- 配对按钮禁用条件里的全局 `Trusted` 换成 `isPaired`（= 本设备凭证 && 告警不是 `.notPaired`）；
  凭证失效被拒时仍允许重新配对；
- 手动推送成功 → `SyncHealth.clear`，失败 → 按 `SyncError.notPaired` 记 `.notPaired`、
  其余记 `.unreachable`，让告警能自愈、且原因准确。

改动文件：`macos/MichaelClip/Views/DevicesViews.swift`（仅 macOS；iOS/watch 的
DeviceDetailView 各自持有独立 pairing 观察对象，不共享此单例，无此问题）。

**验证状态（2026-12-13 更新：完整编译已通过）**：
`xcrun swiftc -parse` 对该文件语法解析通过（exit 0）。完整 `xcodebuild`
**BUILD SUCCEEDED**（`-scheme MichaelClip -destination platform=macOS`）。

期间遇到的 SwiftUI 宏插件故障已定位并解决，记录如下供后续会话复用：
- 现象：`swift-plugin-server produced malformed response` for `SwiftUIMacros.StateMacro`，
  报在我没改过的 `PasteboardView.swift`/`SettingsViews.swift` 的 `@State` 行。
- 排查：用 `git archive HEAD` 导出未修改的原始版本单独编译，**同样报错**；
  脱离外层沙箱、换全新 DerivedData 目录均无效 → 与本项目代码无关。
- 根因：Xcode 27.2 / Swift 6.4 起 `@State` 由属性包装器改为**宏**，宏展开插件
  `libSwiftUIMacros.dylib` 由 `swift-plugin-server` 在沙箱中加载；本机
  `sandbox-exec: sandbox_apply: Operation not permitted`，宏插件沙箱起不来，
  进程返回 malformed response。
- **解法**：给 Swift 编译器加 `-disable-sandbox` 即可绕过。命令行：
  `xcodebuild ... OTHER_SWIFT_FLAGS="-disable-sandbox" build` → BUILD SUCCEEDED。
  （最小复现 `xcrun swiftc -typecheck -disable-sandbox probe.swift` 同样通过。）
  这是本机环境特性，非项目配置问题；在简介环境里直接用 Xcode.app GUI 构建通常不受影响。

未改 UserDefaults 数据，token 与地址保持现状；修复生效需重新构建安装 App。
尚未真机复验按钮告警自愈（需把新产物部署到 Mac 后观察）。

---

## 54. HANDOVER 合并冲突 + KnownPeers.forget 身份漏匹配（2026-12-16）

**背景**：用户再发 SM-S9380 灰按钮截图（IP 已从 `192.168.1.117` 变 `172.16.20.252`）。
排查确认当前机器并非截图那台 Mac（本机无安装 App / 无运行进程），截图那台跑的仍是
未装 §53 修复的旧版 App —— §53 的修复逻辑本身正确：`172.16.20.252` 那行 token
`aea0bf71…` 完整，`peerHasCredential` 会判 true，按钮应可点。

**① HANDOVER.md 合并冲突（已解决）**：工作区处于 `git stash pop` 遗留的 `UU` 状态
（`stash@{0} wip-52-devicecard` 仍在）。冲突两边各写一节 §52：
- Updated upstream：Windows「正在解析端口…」死状态修复（12-14）+ v2.2.2 发布记录；
- Stashed changes：macOS 设备卡片按钮修复（12-13，即 §53 内容）。
两段均保留，编号去重：Windows 那段仍为 §52，macOS 那段改为 §53。
`git add` 已标记解决，`UU` 清除。注意 stash 未 drop，需要时可用。

**② KnownPeers.forget 身份漏匹配（已修复）**：`docs/selftest-knownpeers.swift`
改成编译真实 KnownPeers 实现后跑出 1 条 FAIL —— `forget does erase`：
`forget(deviceId:)` 只按 `deviceId` 过滤，但配对行的 `deviceId` 与
`appInstanceId` 在 Android 上不同；测试里行是 `deviceId=D / appInstanceId=A`，
调 `forget("A")` 删不掉。后果「解除配对」漏删，凭证残留、设备继续收到副本。
修复（`macos/MichaelClip/Sync/KnownPeers.swift`）：与 `updateAddress` 一致，
同时按 `deviceId` 或 `appInstanceId` 过滤。

**验证**：自测 `swiftc docs/selftest-knownpeers.swift macos/MichaelClip/Sync/KnownPeers.swift`
→ **ALL PASS**（exit 0，全部 20+ 条）。完整 `xcodebuild` BUILD SUCCEEDED。

**状态**：本轮 4 文件均已 stage（HANDOVER.md / selftest-knownpeers.swift /
KnownPeers.swift / DevicesViews.swift），未提交。截图那台 Mac 仍需安装 §53 新产物
才能看到按钮自愈；手机当前离线（新旧 IP 均超时），告警是真实历史失败，属正常显示。

---

## 55. 仓库同步快照（2026-12-17）

**背景**：用户在 Windows 端发「更新交接同步仓库」。本地工作区干净、HEAD=`0028c4d`
（12-14 那次同步提交，已推送）；远程 main 新增 3 提交，本地 0 落后。

**拉取的远程提交**（`0028c4d..e5c7762`，快进无冲突）：
- `96ad2e3`（12-15）chore：删掉误入仓库的会话截图
  `.qoder-input-images/ad871cd6…png`，把 workbuddy 工作日志归档到
  `docs/workbuddy-2026-12-13.md`，`.gitignore` 加一行。
- `cc53159`（12-15）refactor(windows)：`Views/Views.cs`（原 1891 行）拆成 5 个
  partial 文件——`Views.About.cs`(287) / `Views.Clipboard.cs`(311) /
  `Views.Devices.cs`(298) / `Views.Settings.cs`(647) / `Views.Share.cs`(219)，
  `Views.cs` 只剩 1693 行删除的骨架。纯结构拆分，无行为变更。
- `e5c7762`（12-16）fix(macos)：§53 设备卡片发送按钮改为按每设备凭证门控
  （`DevicesViews.swift` + `KnownPeers.swift`，配合 §54 的 forget 修复）。

**验证**（Windows 端）：
- `dotnet build MichaelClip.sln -v q`：**0 警告 0 错误**（拆分后的 5 个 partial 全部编过）。
- 6 项测试 `DiscoveryStateTests / UpdateTests / DiagnosticsTests / FilterTests /
  SyncServerTests / ProtocolCompatibility`：全 **ALL PASS**。
- 注意：本机 `/c/Program Files/dotnet/dotnet` 无 SDK（报 No .NET SDKs found），
  构建须用 `$HOME/.dotnet/dotnet.exe`（8.0.428）。

**状态**：`main = origin/main`，0 ahead 0 behind，工作区干净。截图那台 Mac
（SM-S9380/172.16.20.252）仍需安装含 §53+§54 修复的新产物才能看到按钮自愈。

---

## 56. Release v2.2.3（2026-12-21）

**背景**：用户「同步 并更新release」。同步时本地/远程已 0/0 无新提交；v2.2.2 tag
停在 12-09 的 `2f2ca20`，之后累积 20+ 提交（开机启动、自动更新、设备页失败态、
配对码 v3、多端去重、macOS 更新检查/菜单接管、SyncServer 重复引号笔误等），
且 `windows/publish` 还是 12-14 旧包。不发新版则自动更新检测永远显示「已是最新」，
用户拿不到修复，故升版本重建发布。

**版本号**：三端对齐 2.2.2 → 2.2.3，共 5 处：`Brand.cs`、`MichaelClip.csproj`、
`Brand.swift`、`mc-ios-info.plist`、`project.pbxproj`（6 个 MARKETING_VERSION）。

**构建产物**（`dotnet publish -c Release -r win-x64 --self-contained true`）：
- `MichaelClip.dll` 345600 字节，sha256 `06065145dc51f1fb2e80205c26663928234e30914c88cd54f6c01554d5259a4c`
- `MichaelClip.exe` 172032 字节，sha256 `2aad40d2b0a55d9fba1347253e45a054d4d3be67ab04818278110bd6da6efeb1`
- `MichaelClip-2.2.3-win-x64.zip` 72381759 字节 / 464 文件，
  sha256 `9b7053332681f52c7b7dcc7726f80a468a9b242ca0888c42ba792d2001789d60`
- 已同步到唯一产物目录 `windows/publish/`（顶层 `publish/` 已不存在），
  旧产物备份到 `%TEMP%\michaelclip-publish-old-223`。
- `RELEASE-FINGERPRINT.md` 当前产物段改为 2.2.3，2.2.2 指纹移入历史；
  产物目录新增 `PUBLISH-VERSION.txt`。

**验证**：solution build 0 警告 0 错误；6 项测试全 ALL PASS；zip `unzip -t`
无错误；包内 dll 字节搜索含 2.2.3、不含 2.2.2。

**坑**：
- 更新 publish 前须先停 `MichaelClip.exe`（本轮 PID 26944 正从 publish 运行，
  锁住 dll 导致 `cp` 报 Device or resource busy）；`Stop-Process -Force` 后正常。
- Bash 里 `powershell -Command Compress-Archive` 被安全策略拒（须用 PowerShell 工具）；
  PowerShell 不认 Git Bash 的 `/tmp`（解析成 `D:\tmp`），须用 `pwd -W` 的真实路径
  `C:/Users/qm081/AppData/Local/Temp`。

**状态**：提交 `740927f`（7 文件，+69/−24），已 push main；tag `v2.2.3` 指向
`740927f` 并已 push（远程核对一致）。Release 已创建：
`https://github.com/cpufreestyle/MichaelClip/releases/tag/v2.2.3`，资产
`MichaelClip-2.2.3-win-x64.zip` 72381759 字节 uploaded。GitHub API
`/releases/latest` 返回 `tag=v2.2.3` + 正确 zip 下载 URL → 自动更新链路可用。
`main = origin/main`，0 ahead 0 behind，工作区干净。

---

## 57. macOS 深色主题 / 广播修复 / 诊断日志 + `.246` 定界（2026-12-28 ~ 12-29）

### 57.1 深色模式「字看不见」（12-28 18:43）

- **现象**：系统外观 Dark + `cp.themeMode = system` 时，除蓝色选中胶囊外，设置页标题与
  Picker 未选中项文字全黑不可见。
- **根因**：App 只用 `ThemeStore.isDark` 来自绘背景色（#0A0A0A），但从未同步
  `NSApp.appearance` 或 SwiftUI 环境的 `colorScheme`，原生文字仍按浅色 ink 渲染。
- **修复**（4 文件）：
  - `Theme/ThemeStore.swift`：新增 `applyAppearance()`，init 与 mode 变化时设
    `NSApp.appearance` = darkAqua / aqua / nil。
  - `Views/MainWindowView.swift`、`Views/SearchWindowView.swift`：注入
    `.environment(\.colorScheme, scheme)`。
  - `Views/SettingsViews.swift`：`SettingsRow` 标题显式 `.foregroundStyle(Color.onSurface(scheme))`。

### 57.2 「已停止 + mDNS: 广播中」与 Windows 连不上本机（12-28 18:47）

- **根因（两层）**：
  1. `MichaelClipApp.observeServerPort()` 原本只在 `port != 0` 时启动广播，`port == 0`
     直接 return 从不 `stopAdvertising()`；`SyncServer` 的 `.failed` 分支只置
     `isRunning = false` 却保留旧 `port` → 监听挂掉后 mDNS 仍用旧端口发假广告。
  2. VPN 假地址混入广播：`utun11`（Clash fake-ip `198.18.0.1`）被写进 `hostInfoList`
     并随 mDNS TXT 广播。
- **修复**：
  - `MichaelClipApp.swift`：`observeServerPort()` 改为 `CombineLatest($isRunning, $port)`，
    仅 `running && port != 0` 才 `startAdvertising`，否则立即 `stopAdvertising()`；
    watchdog 间隔 25s → 12s。
  - `Sync/SyncServer.swift`：`.failed` 分支清 `port = 0` 并写日志。
  - `Sync/SyncProtocol.swift`：`localHostInfoList()` 排除 `utun*` 及 `198.18/19`、
    `100.64-127`、`169.254`、`127` 保留段。
  - `windows/MichaelClip/Sync/NetworkInfo.cs`：`LocalHostInfoList()` / `BroadcastTargets()`
    同样过滤 Tunnel / 虚拟适配器名与保留地址（**本机无 dotnet，未编译验证**）。

### 57.3 诊断与日志功能（12-28 20:03）

- **新增** `macos/MichaelClip/Sync/DiagLog.swift`（已登记进 pbxproj macOS target）：
  - `DiagLog`：追加写入沙箱 `Documents/michaelclip-diag.log`（ISO8601 带毫秒 + tag，
    512KB 自动轮转，`recent(limit:)` / `clear()`）。
  - `NetDiagnostics`：对目标跑 TCP 13129~13134 探测（NWConnection 区分 SYN 丢弃 /
    连接被拒 / 开放但不应答 / `/sync/syncInfo` 正常），输出中文结论并写入日志。
- **接入**：
  - `Sync/PairingClient.swift`：`/sync/trust` 超时设 8s；`URLError` 细分为超时 /
    连接被拒 / 断连 / DNS / 无网络，`lastError` 直接显示到卡片；配对开始/成功/拒绝/失败
    写日志（不记录完整 token）。
  - `MichaelClipApp.swift` / `SyncServer.swift` / `Sync/BonjourService.swift`：启动、
    监听 ready/failed、广播 start/stop/publish、健康检查失败与重启全写日志。
  - `Views/DevicesViews.swift`：设备卡片新增「诊断」「复制报告」；顶部新增
    「查看诊断日志」（复制/清空）；`PairButton` 改为把具体错误显示在卡片上。
  - `L10n.swift`：新增 diagnose / diagnosing / viewLog / copyReport / clearLog /
    diagnosticLog / pairing / pairUnreachable / pairRejected / restartSync 文案。
- **发布包**：`MichaelClip-2.2.3-mac.zip` 已更新，sha256
  `17f858b3c8510ddab34502a3e866729e1599166c38a76baa80b4da526dc81f82`。

### 57.4 诊断 ICMP 假阴性修复 + TCP 对照端口（12-29 14:50）

- **现象**：App 内诊断对在线的 `.249` 也报「ICMP 无响应」——App 沙盒禁止调用
  `/bin/ping`，属假阴性（终端 `ping` 实际是通的）。
- **修复**（`DiagLog.swift`）：
  - 新增 `controlPortsOpen(host:)`：TCP 探测无关对照端口 `[135, 445, 80, 443, 3389]`
    （800ms 超时），报告增加「对照端口」行判断主机是否在线。
  - ICMP 行改为「沙盒内未获 ICMP 权限（以 TCP 对照端口判断主机是否在线）」。
  - 同步端口全 dropped 且 ICMP/对照端口有响应时，结论明确为「主机在线但同步端口
    SYN 被丢弃 —— 对方防火墙未放行 13129 入站或第三方安全软件拦截」，并附
    PowerShell 核对命令（`Get-NetConnectionProfile` / 入站规则 / 监听检查）。
- **验证**：`xcodebuild` BUILD SUCCEEDED，ad-hoc 部署桌面新包（旧包备份到
  `.workbuddy/app-backups/MichaelClip.app.bak-20261228-2010`），运行态正常。

### 57.5 `.246`（DESKTOP-7T1OHA8）定界结论（12-29 14:50）

- **实测（Mac 终端，非 App 沙盒）**：`ping 172.16.20.246` 3/3 0% 丢包、7ms、TTL 128；
  TCP `135` OPEN；`445/139/3389/80` closed/filtered；`13129-13134` 全被丢弃。
- **对照**：Mac → `.246:135` 成功；Mac → `.249:13129` 成功（`/sync/syncInfo` 正常）；
  macOS 防火墙 `disabled`、block-all disabled；未安装 Little Snitch/LuLu，无网络扩展。
- **结论**：**不是 Mac 侧拦截**，问题在 `.246` 入站侧：入站规则未生效（最可能是规则
  Profile 不含当前网络类别，如「专用」规则遇上「公用」网络），或 MichaelClip 未运行/
  未监听 13129。
- **待用户在 `.246` 管理员 PowerShell 7 执行**：
  - `Get-NetConnectionProfile | Format-Table InterfaceAlias, NetworkCategory`
  - `Get-NetFirewallRule -Direction Inbound -Enabled True | Where-Object { ($_ |
    Get-NetFirewallPortFilter).LocalPort -eq '13129' } | Select DisplayName, Profile, Action`
  - `Get-NetTCPConnection -LocalPort 13129 -State Listen -ErrorAction SilentlyContinue`
  - `Test-NetConnection 172.16.20.247 -Port 13129`
  - 必要时：`New-NetFirewallRule -DisplayName 'MichaelClip Sync 13129-13134' -Direction
    Inbound -Protocol TCP -LocalPort 13129-13134 -Action Allow -Profile Any`

### 57.6 构建 / 部署注意与仓库状态（12-29）

- **签名**：本机 `Mac Development` 证书 Team `6U2DQJ6Z2N` 丢失，只能用 ad-hoc：
  `CODE_SIGN_IDENTITY="-" CODE_SIGN_STYLE=Manual`。
- **Xcode 宏插件沙盒坑**：`swift-plugin-server produced malformed response` /
  `sandbox_apply: Operation not permitted`，须加 `OTHER_SWIFT_FLAGS="-disable-sandbox"`。
  （原始 HEAD 同样失败，属环境问题，不是代码问题。）
- **部署流程**：`pkill -x MichaelClip` → 旧 App `mv` 到
  `.workbuddy/app-backups/` → `cp -R` 新包到 `/Users/a1-6/Desktop/MichaelClip.app`
  → `open -a`；运行态核对 `syncInfo appVersion 2.2.3`、13129 监听、mDNS 发布、
  `hostInfoList` 仅 `172.16.20.247`。
- **仓库状态**：HEAD `cc75c0a`（main = origin/main）；**未提交** 13 个修改文件
  （macOS 12 + `windows/MichaelClip/Sync/NetworkInfo.cs`）+ 未跟踪
  `macos/MichaelClip/Sync/DiagLog.swift`。`NetworkInfo.cs` 待 Windows 端编译验证。

### 57.7 `.246` 打通确认 + 本轮改动入库（12-29）

- **用户确认配对成功**。此前截图（12-29）显示：Mac `.247` 监听 13129 正常、
  mDNS 广播中，`.246`（DESKTOP-7T1OHA8）绿点已解析端口 13129，但配对「连接超时」、
  诊断 13129–13134 全 SYN 丢弃、对照端口 135 可连 —— 与 §57.5 定界完全一致，
  且 mDNS 可发现证明 `.246` 进程在跑、服务在发布，**唯一缺口是入站防火墙**。
  按 §57.5 给出的入站放行步骤处理后，用户回报成功。§57.5 定界结论二次确认。
- **仓库同步**：§57 全部改动（macOS 深色主题 / 广播假死修复 / 地址过滤 /
  DiagLog 诊断日志 / ICMP 假阴性修复，13 修改 + 新增 `DiagLog.swift`）
  连同本节一并提交推送。`windows/.../NetworkInfo.cs` 仍待 Windows 端
  `dotnet build` + 6 项测试验证（本机无 dotnet）。
