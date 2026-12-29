import Foundation
import Network

#if os(macOS)

// MARK: - Append-only diagnostic log
// Persists pairing / sync / discovery events in the sandbox's Documents
// directory so a failed pairing can be diagnosed after the fact, instead of
// guessing from a single generic "cannot connect" line in the UI.

enum DiagLog {
    static let url = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask).first!
        .appendingPathComponent("michaelclip-diag.log")

    private static let lock = NSLock()
    private static let maxBytes = 512 * 1024
    private static let formatter: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f
    }()

    static func write(_ tag: String, _ message: String) {
        let line = formatter.string(from: Date()) + " [" + tag + "] " + message + "\n"
        lock.lock()
        defer { lock.unlock() }
        do {
            if let data = try? Data(contentsOf: url), data.count > maxBytes {
                // Keep the newest half so the log never grows without bound.
                let tail = data.suffix(maxBytes / 2)
                try tail.write(to: url, options: .atomic)
            }
            if FileManager.default.fileExists(atPath: url.path) {
                let handle = try FileHandle(forWritingTo: url)
                defer { try? handle.close() }
                try handle.seekToEnd()
                try handle.write(contentsOf: Data(line.utf8))
            } else {
                try Data(line.utf8).write(to: url, options: .atomic)
            }
        } catch {
            NSLog("MichaelClip: diag log write failed: \(error)")
        }
    }

    /// Last `limit` lines, oldest first, for display or copy in the UI.
    static func recent(limit: Int = 200) -> String {
        lock.lock()
        defer { lock.unlock() }
        guard let text = try? String(contentsOf: url, encoding: .utf8) else { return "" }
        let lines = text.components(separatedBy: "\n").filter { !$0.isEmpty }
        return lines.suffix(limit).joined(separator: "\n")
    }

    static func clear() {
        lock.lock()
        defer { lock.unlock() }
        try? FileManager.default.removeItem(at: url)
    }
}

// MARK: - On-demand network diagnosis, mirrors Windows NetDiagnostics.cs
// Distinguishes the four causes that all look identical from a device card:
//   MichaelClip  — /sync/syncInfo answered on this port
//   refused      — TCP RST: nothing is listening (peer app not running)
//   dropped      — SYN timed out: firewall / network isolation
//   other        — port open but not speaking the sync protocol

@MainActor
enum NetDiagnostics {
    struct PortResult {
        let port: Int
        let state: String
        let detail: String
    }

    private static let candidatePorts = [13129, 13130, 13131, 13132, 13133, 13134]
    /// Unrelated ports used to tell "host is up" from "host is offline" when
    /// raw ICMP is unavailable inside the macOS app sandbox.
    private static let controlPorts = [135, 445, 80, 443, 3389]
    private static let connectTimeoutNs: UInt64 = 1_500_000_000
    private static let controlTimeoutNs: UInt64 = 800_000_000
    private static let httpTimeoutNs: UInt64 = 2_000_000_000

    static func report(host: String, preferredPort: Int = 13129) async -> String {
        let trimmed = host.trimmingCharacters(in: .whitespacesAndNewlines)
        DiagLog.write("DIAG", "begin \(trimmed):\(preferredPort)")
        var lines = ["目标 \(trimmed):\(preferredPort)"]

        let pingMs = await ping(host: trimmed)
        if let ms = pingMs {
            lines.append("  ICMP  : \(ms) ms（主机在线）")
        } else {
            lines.append("  ICMP  : 沙盒内未获 ICMP 权限（以 TCP 对照端口判断主机是否在线）")
        }

        var ports = candidatePorts
        if !ports.contains(preferredPort) { ports.insert(preferredPort, at: 0) }

        var results: [PortResult] = []
        for port in ports {
            let r = await probe(host: trimmed, port: port)
            results.append(r)
            lines.append("  \(port): \(r.detail)")
        }

        let openControls = await controlPortsOpen(host: trimmed)
        lines.append("  对照端口: \(openControls.count > 0 ? openControls.map(String.init).joined(separator: "/") + " 可连（主机在线）" : "均不可连（主机离线或全部入站被拦）")")

        let mc = results.first { $0.state == "mc" }
        let dropped = results.filter { $0.state == "dropped" }.count
        let refused = results.filter { $0.state == "refused" }.count

        lines.append("")
        if let mc {
            lines.append("结论：\(mc.port) 上 MichaelClip 同步服务正常。若配对失败，请核对对方显示的 6 位配对码是否一致、是否过期。")
        } else if refused > 0 && dropped == 0 {
            lines.append("结论：主机可达，但同步端口没有程序监听 —— 对方 MichaelClip 未运行或同步服务未启动。")
        } else if dropped == results.count && (pingMs != nil || !openControls.isEmpty) {
            lines.append("结论：主机在线（ICMP/对照端口有响应），但所有同步端口 SYN 被丢弃 —— 对方防火墙未放行 13129 入站，或第三方安全软件拦截。")
            lines.append("     请对方在 PowerShell 核对当前网络配置文件与入站规则：")
            lines.append("     Get-NetConnectionProfile；Get-NetFirewallRule -Direction Inbound -Enabled True | Where-Object { ($_ | Get-NetFirewallPortFilter).LocalPort -eq '13129' }")
            lines.append("     并确认 MichaelClip 进程在运行：Get-NetTCPConnection -LocalPort 13129 -State Listen")
        } else if dropped == results.count {
            lines.append("结论：所有同步端口无响应 —— 对方离线、防火墙拦截，或路由器开启了 AP 隔离。")
        } else {
            lines.append("结论：端口状态混杂，请按上面逐行结果排查对方防火墙与应用状态。")
        }

        let text = lines.joined(separator: "\n")
        DiagLog.write("DIAG", "\n" + text + "\n")
        return text
    }

    /// ICMP echo via /bin/ping, best effort: the sandbox may deny spawning it.
    private static func ping(host: String) async -> Int? {
        await Task.detached(priority: .utility) {
            let proc = Process()
            proc.executableURL = URL(fileURLWithPath: "/bin/ping")
            proc.arguments = ["-c", "1", "-t", "1200", host]
            let pipe = Pipe()
            proc.standardOutput = pipe
            proc.standardError = pipe
            do {
                try proc.run()
                let data = pipe.fileHandleForReading.readDataToEndOfFile()
                proc.waitUntilExit()
                guard proc.terminationStatus == 0 else { return nil }
                let out = String(data: data, encoding: .utf8) ?? ""
                return out.range(of: "time=").flatMap { r in
                    let rest = out[r.upperBound...]
                    let digits = rest.prefix(while: { $0.isNumber || $0 == "." })
                    return Double(digits).map { Int($0) }
                }
            } catch {
                return nil
            }
        }.value
    }

    /// Lightweight TCP connect check on unrelated ports to establish liveness
    /// when the sandbox denies spawning /bin/ping.
    private static func controlPortsOpen(host: String) async -> [Int] {
        var open: [Int] = []
        for port in controlPorts {
            guard let nwPort = NWEndpoint.Port(rawValue: UInt16(port)) else { continue }
            let conn = NWConnection(host: NWEndpoint.Host(host), port: nwPort, using: .tcp)
            let isOpen: Bool = await withTaskGroup(of: Bool.self) { group in
                group.addTask {
                    await withCheckedContinuation { (cont: CheckedContinuation<Bool, Never>) in
                        let once = Once()
                        let finish: @Sendable (Bool) -> Void = { value in
                            once.run { cont.resume(returning: value) }
                        }
                        conn.stateUpdateHandler = { state in
                            switch state {
                            case .ready: finish(true)
                            case .failed, .cancelled: finish(false)
                            default: break
                            }
                        }
                        conn.start(queue: .global())
                    }
                }
                group.addTask {
                    try? await Task.sleep(nanoseconds: controlTimeoutNs)
                    return false
                }
                let first = await group.next() ?? false
                await group.cancelAll()
                conn.cancel()
                return first
            }
            if isOpen { open.append(port) }
        }
        return open
    }

    private final class Once: @unchecked Sendable {
        private let lock = NSLock()
        private var done = false
        func run(_ body: () -> Void) {
            lock.lock()
            guard !done else { lock.unlock(); return }
            done = true
            lock.unlock()
            body()
        }
    }

    private enum ConnectOutcome {
        case ready(NWConnection)
        case failed(NWError)
        case cancelled
        case timedOut
    }

    private static func probe(host: String, port: Int) async -> PortResult {
        guard let nwPort = NWEndpoint.Port(rawValue: UInt16(port)) else {
            return PortResult(port: port, state: "other", detail: "无效端口")
        }
        let conn = NWConnection(host: NWEndpoint.Host(host), port: nwPort, using: .tcp)
        let outcome: ConnectOutcome = await withTaskGroup(of: ConnectOutcome.self) { group in
            group.addTask {
                await withCheckedContinuation { (cont: CheckedContinuation<ConnectOutcome, Never>) in
                    let once = Once()
                    let finish: @Sendable (ConnectOutcome) -> Void = { o in
                        once.run { cont.resume(returning: o) }
                    }
                    conn.stateUpdateHandler = { state in
                        switch state {
                        case .ready: finish(.ready(conn))
                        case .failed(let err): finish(.failed(err))
                        case .cancelled: finish(.cancelled)
                        default: break
                        }
                    }
                    conn.start(queue: .global())
                }
            }
            group.addTask {
                try? await Task.sleep(nanoseconds: connectTimeoutNs)
                return .timedOut
            }
            let first = await group.next() ?? .timedOut
            if case .ready = first { return first }
            conn.cancel()
            return first
        }

        switch outcome {
        case .failed(let err):
            if case .posix(let e) = err, e == .ECONNREFUSED {
                return PortResult(port: port, state: "refused", detail: "连接被拒绝：该端口没有程序监听")
            }
            return PortResult(port: port, state: "dropped",
                              detail: "无响应：SYN 被丢弃（防火墙/网络隔离，\(err.localizedDescription)）")
        case .timedOut, .cancelled:
            return PortResult(port: port, state: "dropped", detail: "无响应：SYN 被丢弃（防火墙/对方离线）")
        case .ready(let connection):
            defer { connection.cancel() }
            let body = await requestSyncInfo(on: connection, host: host, port: port)
            if body.contains("endpointInfo") {
                return PortResult(port: port, state: "mc", detail: "MichaelClip 同步服务（/sync/syncInfo 正常）")
            }
            if body.isEmpty {
                return PortResult(port: port, state: "other",
                                  detail: "端口开放但不应答 HTTP（可能被其他服务占用或监听卡死）")
            }
            return PortResult(port: port, state: "other", detail: "端口开放但不是 MichaelClip")
        }
    }

    private static func requestSyncInfo(on connection: NWConnection, host: String, port: Int) async -> String {
        let req = "GET /sync/syncInfo HTTP/1.1\r\nHost: \(host):\(port)\r\nConnection: close\r\n\r\n"
        await withCheckedContinuation { (cont: CheckedContinuation<Void, Never>) in
            connection.send(content: Data(req.utf8), completion: .contentProcessed { _ in cont.resume() })
        }
        return await withTaskGroup(of: String.self) { group in
            group.addTask {
                await withCheckedContinuation { (cont: CheckedContinuation<String, Never>) in
                    var received = Data()
                    func receive() {
                        connection.receive(minimumIncompleteLength: 1, maximumLength: 65536) { data, _, isComplete, error in
                            if let data { received.append(data) }
                            if isComplete || error != nil || received.count >= 65536 {
                                cont.resume(returning: String(data: received, encoding: .utf8) ?? "")
                            } else {
                                receive()
                            }
                        }
                    }
                    receive()
                }
            }
            group.addTask {
                try? await Task.sleep(nanoseconds: httpTimeoutNs)
                return ""
            }
            return await group.next() ?? ""
        }
    }
}

#endif
