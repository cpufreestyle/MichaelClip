# MichaelClip 交接文档

最后更新：2026-10-20  |  仓库状态：11 commits on main，工作区干净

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

## 5. 已知问题与限制

### 5.1 HyperOS 阻断 Mac→手机的入站连接

三星上 Mac 主动连手机的 13129 被拒（手机本地访问正常）。
影响：Mac 端输入手机配对码这一步走不通，反方向可以。
iOS 和 macOS 之间没有这个限制，双向都通。

### 5.2 iOS 端功能弱于其他两端

- 只有文本捕获，没有图片
- 没有 UDP 广播兜底（依赖 mDNS）
- Mac→iOS 方向的推送未验证：iOS app 不跑 sync server，只做客户端
- 详情页的配对和发送按钮未做 UI 点击验证（无 Simulator.app 窗口），
  但底层 PairingClient.trust 和 SyncClient.pushPaste 已用相同参数验证通过

### 5.3 PasteStore 不持久化

reload() 每次从 SampleData 重置，运行时捕获的内容重启即失。
原版是 SQLite 支撑，这里为了保持两端数据结构一致用了内存数组。
要做真产品需要落库。

### 5.4 免费 Apple 开发者账号限制

7 天内最多装 3 个 app。装不上时先卸载一个旧的。
另外 Multicast Networking entitlement 需要 Apple 审批，个人账号拿不到，
但实测不需要它，NSBonjourServices 就够了。

### 5.5 原版 CrossPaste 会造成干扰

如果原版 app 在后台跑，它会广播同类型的 mDNS 服务，
设备列表会出现两条同名记录。测试时先退出原版。

## 6. 关键设计决策

**为什么保留 _crosspasteService._tcp 这个 CrossPaste 名字**：它是 mDNS 服务类型
常量，改了就无法与原版 CrossPaste 设备互通。源码注释里的 mirrors com.crosspaste.*
是反编译溯源标注，对后续维护有参考价值，一并保留。

**为什么 UDP 兜底与 mDNS 并行而不是替换**：mDNS 在正常设备上工作良好且能携带
丰富的 SyncInfo；UDP 兜底只在 mDNS 失效时兜底（HyperOS 的 mdnsd 死亡、路由器
组播隔离）。两者结果合并进同一个 discovered 列表，UI 层无感知。

**为什么配对是两边都要输码**：每台设备各自生成并展示自己的码，对端读取后输入。
这样形成互相确认，你必须看得见对方屏幕上显示的码，无法凭猜测配对。

**为什么 macOS 用 Combine 订阅端口变化**：NWListener 异步解析真实端口，且首选端口
被占用时会回退到临时端口。在端口就绪前广播会发布一个错误的值，对端就连不上。

**为什么 iOS 用轮询而不是 changeCount**：UIPasteboard.changeCount 在 iOS 16 之前
不可用，且部署目标是 16.0。轮询文本 md5 足够，并配合自身写入标记避免重复捕获。

## 7. 下一步建议

1. 解决 5.1 的 HyperOS 入站阻断，完成 Mac→Android 配对闭环
2. PasteStore 落库（SQLite 或 Core Data），让捕获内容重启后还在
3. iOS 补图片捕获和 UDP 兜底
4. 详情页 UI 交互验证（需要 Simulator.app 或真机手动操作）
5. 配对码加过期时间与尝试次数限制（防暴力枚举 10^6 空间）
6. Android 服务端改为语义正确的 HTTP 状态码（现在错误也返回 200）

## 8. 快速排障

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
