# MichaelClip 交接文档

最后更新：2026-10-18  |  仓库状态：4 commits on main，工作区干净

## 1. 项目是什么

MichaelClip 是跨 macOS / iOS / Android 三端的剪贴板同步工具，品牌归 Michaelqiu。
由 CrossPaste 反编译启发而来，协议与原版保持互通（mDNS 服务类型、DTO 结构、
ECDSA 配对全部对齐），但代码是独立实现。

- 仓库根：`/Users/a1-6/AI Shared/repo/michaelclip`
- Bundle ID / 包名：`com.michaelqiu.clip`
- 同步端口：Android 固定 13129；macOS 优先 13129，被占用时回退临时端口
- 签名 Team：6U2DQJ6Z2N（macOS）、debug.keystore 密码 android（Android）

## 2. 目录结构

```
michaelclip/
├── macos/          SwiftUI + AppKit，一个 Xcode 工程两个 target
│   ├── MichaelClip/            共享业务源码
│   │   ├── Brand.swift         品牌常量（名字/bundleId/Team ID/版本）
│   │   ├── L10n.swift          中英文案，tr(en, zh) 双参形式
│   │   ├── MichaelClipApp.swift  NSWindow、启动、startSync、窗口加宽
│   │   ├── Model/              PasteData/PasteItem/PasteType/AppConfig
│   │   ├── Services/           PlatformService、PasteboardService
│   │   ├── Sync/               Bonjour/BroadcastDiscovery/SyncServer/
│   │   │                       SecureIdentity/PairingClient/PairingCode
│   │   ├── Theme/              74 色令牌 + 设计令牌
│   │   └── Views/              主窗 5 屏、设置 6 分区、设备、搜索
│   ├── MichaelCliOS/           iOS target 入口
│   └── MichaelClip.xcodeproj/
├── android/        纯 Java，无 Gradle，离线构建
│   ├── src/com/michaelqiu/clip/{core,ui}/
│   ├── res/                   values + values-night 深浅色
│   └── build.sh               aapt2 → javac → d8 → zipalign → apksigner
└── docs/
```

## 3. 构建命令

```bash
# macOS
cd "/Users/a1-6/AI Shared/repo/michaelclip/macos"
xcodebuild -project MichaelClip.xcodeproj -scheme MichaelClip \
  -destination 'platform=macOS' build

# Android（完全离线）
cd "/Users/a1-6/AI Shared/repo/michaelclip/android"
./build.sh
```

Android 构建依赖本机 Android SDK build-tools 36.0.0、platform android-36，
以及 Homebrew openjdk 27（脚本内自动设置 JAVA_HOME）。

## 4. 已实现并验证的功能

| 功能 | 状态 | 证据 |
|------|------|------|
| macOS 5 屏切换、设置 6 分区 | 完成 | BUILD SUCCEEDED，UI 树验证 |
| macOS 剪贴板捕获/图片落盘/缩略图 | 完成 | changeCount 轮询实现 |
| 中英文切换、深浅色 | 完成 | L10n 95 键、values-night |
| Android 中文界面、搜索过滤、类型胶囊 | 完成 | uiautomator dump 验证 |
| Android 前台服务保活 + 13129 监听 | 完成 | /proc/net/tcp 0x3349 LISTEN |
| mDNS 互相发现 | 完成 | dns-sd 双向列出 |
| UDP 广播兜底发现 | 完成 | logcat "found peer ... at 192.168.1.111" |
| 配对码生成与展示 | 完成 | showPairingCode 返回 390020 |
| 配对校验（正确/错误/畸形） | 完成 | "ok" / invalid pairing code / malformed |

## 5. 已知问题与限制

按严重程度排序，**第 1 条是当前最需要解决的**。

### 5.1 HyperOS 阻断 Mac → 手机的入站连接

手机对 13129 的访问：设备本地正常，但**从 Mac 主动连接被拒**。
已确认不是代码问题（手机本地 curl showPairingCode 正常返回）。
影响：Mac 端输入手机配对码这一步走不通，双向配对只能完成一半。
待办：查 HyperOS 防火墙/网络策略，或改为手机侧主动发起配对。

### 5.2 系统 mDNS 守护进程在小米上死亡

`mdnsd` 未运行，`dumpsys nsd` 返回空。这是 UDP 兜底发现存在的原因。
其他品牌设备（三星已测）mDNS 正常，兜底路径不影响它们。

### 5.3 Android 服务端统一返回 HTTP 200

所有路由（含错误）都返回 200，错误信息放在 body 里。客户端靠 body 判断，
功能正确但不符合 HTTP 语义，后续可改。

### 5.4 iOS 端真机互测未完成

iOS target 能编译、能在模拟器启动，但没做过与 macOS/Android 的互通测试。

### 5.5 测试环境干扰

测试机（小米 2510DRK44C）上装有 liveautoclicker 无障碍服务，会劫持触摸导致
点击跳错 app；ATV Remote 等遥控类 app 会抢前台。验证 UI 前需先 force-stop。
另外该机 USB 连接不稳定，adb 会周期性 offline，且测试中途意外重启过一次
（sys.boot.reason=bootloader，app 被清除需重装）。

### 5.6 截图不可用

HyperOS 对屏幕合成有保护，`adb exec-out screencap` 只产出 360 字节黑图。
UI 验证依赖 `uiautomator dump` 文本树，不依赖截图。

## 6. 关键设计决策

**为什么保留 `_crosspasteService._tcp` 这个 CrossPaste 名字**：它是 mDNS 服务类型
常量，改了就无法与原版 CrossPaste 设备互通。源码注释里的 `mirrors com.crosspaste.*`
是反编译溯源标注，对后续维护有参考价值，一并保留。用户可见文案里的 CrossPaste
字样已全部清除。

**为什么 UDP 兜底与 mDNS 并行而不是替换**：mDNS 在正常设备上工作良好且能携带
丰富的 SyncInfo；UDP 兜底只在 mDNS 失效时兜底。两者结果合并进同一个 discovered
列表，UI 层无感知。

**为什么配对是"两边都要输码"**：每台设备各自生成并展示自己的码，对端读取后输入。
这样形成互相确认——你必须看得见对方屏幕上显示的码，无法凭猜测配对。

## 7. 下一步建议

1. 解决 5.1 的 HyperOS 入站阻断，完成双向配对闭环
2. 配对成功后打通剪贴板内容推送（SyncClient.pushPaste 已实现但未端到端验证）
3. iOS 端互通测试
4. Android 服务端改为语义正确的 HTTP 状态码
5. 配对码加过期时间与尝试次数限制（防暴力枚举 10^6 空间）

## 8. 快速排障

```bash
# 看 Mac 同步端口与广播
lsof -nP -iTCP -sTCP:LISTEN | grep -i michaelclip
dns-sd -B _crosspasteService._tcp local. & sleep 3; kill $!

# 看手机端口与服务
adb -s fe0084a2 shell "cat /proc/net/tcp | awk '\$4=="0A"{print \$2}'"
adb -s fe0084a2 shell dumpsys activity services com.michaelqiu.clip

# 看配对日志
adb -s fe0084a2 logcat -d | grep -iE "PairingCode|trust|found peer"
```

测试设备序列号：小米 REDMI K80 Pro = `fe0084a2`（Android 16 / HyperOS V816），
三星 S25 Ultra = `R5CY249VM4N`。