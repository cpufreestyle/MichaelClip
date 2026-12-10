# MichaelClip 发布产物指纹（权威记录）

> 此文件被 git 跟踪，是当前发布产物的**唯一权威指纹来源**。
> `publish/` 与 `windows/publish/` 均被 `.gitignore` 忽略、不被 git 跟踪，
> 无法用 `git checkout` 恢复历史产物。部署前**必须**核对此文件的 dll sha256。

## 当前产物（核对于 2026-12-10）

- **版本**：2.2.2（含开机启动开关）
- **dll sha256**：`f10d5247bf72a8532e6e1171aef3aaf28f275c5bc6df0031403ef1e9b77a0a2e`
- **dll 大小**：335872 字节
- **dll 构建时间**：2026-12-09 20:25:54
- **exe sha256**：`6fd5f7b694459384c1cbc3277ccb397bc3c67ba9276becf782dd7a7d0c98bd67`
- **exe 大小**：159232 字节

两处 publish 目录内容完全一致（dll sha256 相同）：

| 位置 | dll mtime |
|---|---|
| `MichaelClip/windows/publish/` | 12/9 20:25:54 |
| `publish/`（顶层，桌面/启动快捷方式指向） | 12/9 20:26:25 |

## 特性标记（缺一即为旧包，勿用于部署）

- `UpdateChecker` — 自动更新检查（v2.2.2 官方）
- `StartupManager` — 开机启动开关（本次新增）
- `ImageSync`（`/pull/file`）— 图片剪贴板同步
- 版本字符串 `2.2.2`

## 防降级约定

1. 每次构建后，构建流程向两个 publish 目录写入 `PUBLISH-VERSION.txt`
   （版本 + dll/exe sha256 + 特性清单），并同步更新本文件。
2. 部署到 `.249` 等机器前，先比对目标机 `MichaelClip.dll` 的 sha256 与本文件
   是否一致；不一致即可能为旧包，**不得直接覆盖部署**。
3. 旧版本只能从 GitHub Releases（官方 zip）或重新构建获得，
   **不能**用 `git checkout`/`git stash` 恢复 publish 目录。

## 历史（已被覆盖，仅存档）

- v2.2.1 时代产物：`windows/publish/MichaelClip.dll` 334336 字节（12/9 16:45:47）
  —— 已被上表 2.2.2 构建覆盖，无法从 git 找回（publish 不被跟踪）。
