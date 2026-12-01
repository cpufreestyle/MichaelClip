# MichaelClip 同步协议

## 端口

- Android 端固定监听 **13129**
- macOS SyncServer 采用端口回退策略：13130 → 13129 → 13131
- Windows 端监听 **13129**，被占用时向上试 13130~13134
- 发现扫描覆盖：13129、13130~13134、49152~49156（macOS 可能拿到临时端口）

## 发现机制（三层降级）

三端都要按这个顺序尝试，任一层命中即可，不必等上一层超时：

1. **mDNS** — 服务类型 `_crosspasteService._tcp`，多播地址 224.0.0.251:5353
2. **UDP 广播 probe** — 端口 13129，负载 `MICHAELCLIP-DISCOVER-V1|<设备名>`，
   收到者直接回包给源地址
3. **TCP 子网扫描** — 对本机 /24 的上述端口做 280ms 超时的 connect，
   对连通的地址拉 `/sync/syncInfo`

实测过的失效条件（都很常见，不要假设第 1、2 层一定能用）：

| 场景 | 结果 |
|---|---|
| 企业/酒店 Wi-Fi、AP 开了 client isolation | mDNS 与 UDP 广播**全部丢弃**，连 `_airplay._tcp` 都查不到 |
| Android 端 | 只开 TCP 13129，**UDP 13129 未监听**，单播 probe 会收到 ICMP port unreachable |
| 装了 Clash / Shadowrocket 等系统代理 | 发往 172.16.x.x 的 HTTP **被代理接管** |

因此：**任何桌面端的 HTTP 客户端都必须显式关闭代理**
（.NET 用 `SocketsHttpHandler { UseProxy = false }`）。否则请求本机或对端地址时
会拿回代理转发的另一台设备的 `syncInfo`，表现为设备列表里的 IP 是错的
（例如显示成本机 Hyper-V 虚拟网卡地址）。

## 配对流程

1. 发起端通过 Bonjour 发现对端
2. 调用 `/sync/trust`（需携带 `appInstanceId` 请求头）
3. 对端返回 token；发起端本地生成密钥对并注册信任关系

## 签名

- 算法：ECDSA P-256 + SHA-256
- 编码：DER
- 签名内容（canonical）：`base64(signPub) + base64(cryptPub) + token + timestamp`

## 已知限制

- macOS 本地网络权限需要用户在系统设置手动允许；**权限变更后必须完全退出
  应用再启动**，对已运行进程不生效。表现为进程活着但 13129 不监听
- 桌面端与 Android 端当前已验证互通（Mac → 三星 S25 Ultra 推送成功）
- iOS 端协议实现完成但真机互测未完成
- Windows ↔ Windows 已验证互通（同一子网内 UDP probe + mDNS 均可用时）
