# MichaelClip 交接文档

最后更新：2026-10-29  |  仓库状态：main + 未提交的 watchOS 支持（见第 10 节）

## 1. 项目是什么

MichaelClip 是跨 macOS / iOS / Android 三端的剪贴板同步工具，品牌归 Michaelqiu。
由 CrossPaste 反编译启发而来，协议与原版保持互通（mDNS 服务类型、DTO 结构、
ECDSA 配对全部对齐），但代码是独立实现。

- 仓库根：`/Users/a1-6/MichaelClip`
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

## 6. 剩余已知问题与限制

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
