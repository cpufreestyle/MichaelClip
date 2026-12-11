# MichaelClip 发布产物指纹（权威记录）

> 此文件被 git 跟踪，是当前发布产物的**唯一权威指纹来源**。
> `publish/` 与 `windows/publish/` 均被 `.gitignore` 忽略、不被 git 跟踪，
> 无法用 `git checkout` 恢复历史产物。部署前**必须**核对此文件的 dll sha256。

## 当前产物（核对于 2026-12-11）

- **版本**：2.2.2 + 开机启动开关 + 12-11 修复（`/sync/token` 凭证自愈等）
- **dll sha256**：`841d2b72b4b4465ab2784b82bbcec34d1666d77844448ce8621f58da8bd27a12`
- **dll 大小**：340480 字节
- **dll 构建时间**：2026-12-11 11:35:24
- **exe sha256**：`2b5e44b51be17a9382b556bd9ea8e8ee99087b9823a5dee34871d8d06d297ac3`
- **exe 大小**：159232 字节

两处 publish 目录内容完全一致（dll sha256 相同）：

| 位置 | dll mtime |
|---|---|
| `MichaelClip/windows/publish/` | 12/11 11:35:24 |
| `publish/`（顶层，桌面/启动快捷方式指向） | 12/11 11:35（覆盖同步） |

## 特性标记（缺一即为旧包，勿用于部署）

- `UpdateChecker` — 自动更新检查（v2.2.2 官方）
- `StartupManager` — 开机启动开关（本仓库新增）
- `ImageSync`（`/pull/file`）— 图片剪贴板同步
- `HandleTokenRequest`（`/sync/token`）— 凭证自愈端点（12-11 修复，**旧包 404**）
- 版本字符串 `2.2.2`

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
