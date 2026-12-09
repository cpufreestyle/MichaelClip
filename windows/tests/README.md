# Windows 端测试

四个独立的控制台工程，共享 `MichaelClip` 的同步层源码（不含 WPF UI），
因此同步逻辑可以在任何 OS 上验证，不必等 Windows 机器。

```bash
export PATH=/tmp/dotnet:$PATH     # 或本机 dotnet
cd /Users/a1-6/AI Shared/repo/michaelclip-android/windows

dotnet run --project tests/ProtocolCompatibility.csproj -v q --nologo
dotnet run --project tests/SyncServerTests.csproj       -v q --nologo
dotnet run --project tests/InteropTests.csproj          -v q --nologo
dotnet run --project tests/StartupTests.csproj          -v q --nologo
```

| 工程 | 覆盖 |
|------|------|
| ProtocolCompatibility | 用**真实 Mac 的 SyncInfo** 反序列化，校验 JSON 字段名、TXT 分块、`PickBestHost`、Paste 载荷键名 |
| SyncServerTests | 起服务端跑完整链路：syncInfo → 配对码 → trust → push → pull；无 token 403、跨 peer token 403、错码 403、未知路由 404 |
| InteropTests | 与**局域网内真实 Mac** 配对并推送，marker 原样读回；校验 KnownPeers 行键、appInstanceId、token |
| StartupTests | 模拟 `App.OnStartup` 起全部服务，跑 6 秒验证 mDNS 发现真机、端口回退、密钥生成、干净停机 |

## 已知边界

- **mDNS**：macOS 的 `NWListener` 会把 additional 段的压缩指针指进 rdata，
  没有解析器能当名字读。因此 Windows 端不用 PTR 答案里的 TXT，而是从答案中
  取实例名，再走 HTTP `/sync/syncInfo` 拿完整信息（与 Swift 端
  `fetchViaConnection` 同一条路）。UDP 广播兜底在 macOS 宿主上没验证
  （`127.0.0.1` 之外没有广播域），Windows 真机上应可用。
- **端口**：`HttpListener` 不接受前缀里写 0，所以回退是固定列表
  13129→13134，不像 macOS 那样能拿到 OS 指的临时端口。
- **剪贴板**：只捕获文本。图片/文件格式没接，与 iOS 端当前的取舍一致。
- 这些测试在 macOS 上交叉编译运行（`EnableWindowsTargeting`），
  跑的是 Windows 专属代码路径（`HttpListener`、WPF 之外的同步层）。
