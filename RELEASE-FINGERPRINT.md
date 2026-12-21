# MichaelClip 发布产物指纹（权威记录）

> 此文件被 git 跟踪，是当前发布产物的**唯一权威指纹来源**。
> `publish/` 与 `windows/publish/` 均被 `.gitignore` 忽略、不被 git 跟踪，
> 无法用 `git checkout` 恢复历史产物。部署前**必须**核对此文件的 dll sha256。

## 当前产物（核对于 2026-12-21）

- **版本**：2.2.3（含 v2.2.2 之后全部修复：开机启动开关、设备页失败态+诊断/重试、
  中转推送 60s 退避、配对码 v3/token 不轮换、多端去重、SyncServer 重复引号笔误修复等）
- **dll sha256**：`06065145dc51f1fb2e80205c26663928234e30914c88cd54f6c01554d5259a4c`
- **dll 大小**：345600 字节
- **dll 构建时间**：2026-12-21 22:26:18
- **exe sha256**：`2aad40d2b0a55d9fba1347253e45a054d4d3be67ab04818278110bd6da6efeb1`
- **exe 大小**：172032 字节
- **发布 zip**：`MichaelClip-2.2.3-win-x64.zip` 72381759 字节 / 464 文件，
  sha256 `9b7053332681f52c7b7dcc7726f80a468a9b242ca0888c42ba792d2001789d60`

publish 目录（顶层 `publish/` 已不存在，唯一产物目录）：

| 位置 | dll mtime |
|---|---|
| `windows/publish/` | 12/21 22:26:18 |

同目录 `PUBLISH-VERSION.txt` 含版本 + dll/exe sha256 + 特性清单，可直接核对。

## 特性标记（缺一即为旧包，勿用于部署）

- `UpdateChecker` — 自动更新检查
- `StartupManager` — 开机启动开关
- `ImageSync`（`/pull/file`）— 图片剪贴板同步
- `HandleTokenRequest`（`/sync/token`）— 凭证自愈端点
- `DeviceResolveFailed` — 设备页失败态 + 诊断/重试
- `PushFailureBackoff` — 中转推送 60s 退避
- `PairingVersion3` — 配对码 v3
- 版本字符串 `2.2.3`

### 验证 `/sync/token` 端点

对运行中的应用发 `POST /sync/token`：返回 **403** = 端点存在（无凭证被拒，正常）；
返回 **404** = 旧包，凭证被抹后无法自愈，**不得用于部署 `.249`**。

## 防降级约定

1. 每次构建后，构建流程向两个 publish 目录写入 `PUBLISH-VERSION.txt`
   （版本 + dll/exe sha256 + 特性清单），并同步更新本文件。
2. 部署到 `.249` 等机器前，先比对目标机 `MichaelClip.dll` 的 sha256 与本文件
   是否一致；不一致即可能为旧包，**不得直接覆盖部署**。
3. 旧版本只能从 GitHub Releases（官方 zip）或重新构建获得，
   **不能**用 `git checkout`/`git stash` 恢复 publish 目录。

## 历史（已被覆盖，仅存档）

- v2.2.1 时代产物：`windows/publish/MichaelClip.dll` 334336 字节（12/9 16:45:47）
  —— 已被覆盖，无法从 git 找回（publish 不被跟踪）。
- v2.2.2 初版产物：dll `f10d5247…` 335872 字节（12/9 20:25:54）
  —— 含开机启动开关，但**不含** 12-11 的 `/sync/token` 等修复，已被上表新构建覆盖。
- v2.2.2 稳定产物：dll `841d2b72…` 340480 字节（12/11 11:35:24），exe `2b5e44b5…`
  159232 字节 —— 含 `/sync/token` 自愈，但**不含** 12-14 之后的设备页失败态、
  配对码 v3、去重等修复；已被 2.2.3 覆盖。
