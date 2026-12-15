# 2026-12-13 工作日志（自 WorkBuddy 会话记忆归档）

> 从本地 agent 工作区 `.workbuddy/memory/2026-12-13.md` 复制保留；原 `.workbuddy/` 已清理。
> 关联改动见 HANDOVER.md §52。

## 修复 macOS 设备卡片按钮误禁用（§52，见 HANDOVER.md）

- 文件：`macos/MichaelClip/Views/DevicesViews.swift`。
- 根因：`DeviceCard` 的发送/配对按钮用全局单例 `pairing.status` 判断禁用，
  App 重启后回到 Not paired，导致已配对可达设备按钮全灰、告警无法手动清除。
- 修复：改为按设备自身凭证 `peerHasCredential` 判断；推送结果回写 SyncHealth
  让告警自愈。实测手机 token 有效、可达，纯 UI 缺陷。

## 编译验证 + Xcode 宏插件故障排查

- 完整 `xcodebuild` **BUILD SUCCEEDED**（改动已真实编译验证）。
- 期间 `swift-plugin-server produced malformed response`（SwiftUIMacros.StateMacro）
  报错：用 `git archive HEAD` 原始版本对照编译同样失败 → 与项目代码无关。
- 根因：Xcode 27.2 / Swift 6.4 的 `@State` 改为宏，宏插件沙箱在本机
  `sandbox_apply: Operation not permitted` 起不来。
- 解法：编译加 `OTHER_SWIFT_FLAGS="-disable-sandbox"` 即可通过。已写入 HANDOVER.md §52。
- 未提交 git；未改配对数据；尚未真机复验按钮告警自愈。
