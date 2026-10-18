# MichaelClip 同步协议

## 端口

- Android 端固定监听 **13129**
- macOS SyncServer 采用端口回退策略：13130 → 13129 → 13131

## 配对流程

1. 发起端通过 Bonjour 发现对端
2. 调用 `/sync/trust`（需携带 `appInstanceId` 请求头）
3. 对端返回 token；发起端本地生成密钥对并注册信任关系

## 签名

- 算法：ECDSA P-256 + SHA-256
- 编码：DER
- 签名内容（canonical）：`base64(signPub) + base64(cryptPub) + token + timestamp`

## 已知限制

- macOS 本地网络权限需要用户在系统设置手动允许
- 桌面端与 Android 端当前已验证互通（Mac → 三星 S25 Ultra 推送成功）
- iOS 端协议实现完成但真机互测未完成
