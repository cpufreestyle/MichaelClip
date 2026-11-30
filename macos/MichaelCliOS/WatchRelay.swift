import Foundation
import WatchConnectivity
#if canImport(UIKit)
import UIKit
#endif

// MARK: - iPhone -> Watch relay
// A physical Apple Watch has no LAN path of its own: its traffic is proxied
// through the paired iPhone, so mDNS discovery from the Mac/Android side never
// finds it. WatchConnectivity is the supported transport instead, so the
// phone forwards every paste it captures or receives to the watch and the
// watch's own sends come back the same way.

@MainActor
final class WatchRelay: NSObject, ObservableObject {
    static let shared = WatchRelay()

    /// Mirrors the session's reachability so Settings can say whether a watch
    /// is actually attached.
    @Published private(set) var isWatchReachable = false
    @Published private(set) var isPaired = false

    private var activated = false

    nonisolated private static func diag(_ msg: String) {
        let url = AppPaths.logs.appendingPathComponent("watch-relay.log")
        let line = "\(Date()) \(msg)\n"
        if let data = line.data(using: .utf8) {
            if let handle = try? FileHandle(forWritingTo: url) {
                handle.seekToEndOfFile()
                handle.write(data)
                try? handle.close()
            } else {
                try? data.write(to: url)
            }
        }
    }

    private override init() {
        super.init()
    }

    func start() {
        guard WCSession.isSupported() else { return }
        Self.diag("start: activating WCSession")
        guard !activated else { return }
        activated = true
        let session = WCSession.default
        session.delegate = self
        session.activate()
    }

    /// Sends one paste to the watch. Uses the application context so a paste
    /// made while the watch app is suspended still lands when it next wakes;
    /// reachable watches also get a live message for immediate display.
    func send(_ item: PasteData) {
        guard WCSession.isSupported() else { return }
        Self.diag("send: item id=\(item.id) text=\(item.pasteAppearItem.text ?? "")")
        let session = WCSession.default
        guard session.activationState == .activated else { return }
        let payload = WatchRelay.encode(item)

        do {
            try session.updateApplicationContext(payload)
            Self.diag("send: updateApplicationContext succeeded")
        } catch {
            Self.diag("send: updateApplicationContext error=\(error.localizedDescription)")
        }

        if session.isReachable {
            session.sendMessage(payload, replyHandler: nil, errorHandler: nil)
        } else {
            session.transferUserInfo(payload)
        }
    }

    private static func encode(_ item: PasteData) -> [String: Any] {
        var payload: [String: Any] = [
            "id": item.id,
            "appInstanceId": item.appInstanceId,
            "favorite": item.favorite,
            "pasteType": item.pasteType.rawValue,
            "source": item.source,
            "size": item.size,
            "hash": item.hash,
            "createTime": item.createTime,
            "remote": true,
            "pasteSearchContent": item.pasteSearchContent ?? item.pasteAppearItem.text ?? item.pasteAppearItem.url ?? "",
        ]
        let appear = item.pasteAppearItem
        if let text = appear.text { payload["text"] = text }
        if let url = appear.url { payload["url"] = url }
        if let html = appear.html { payload["html"] = html }
        if let color = appear.color { payload["color"] = color }
        return payload
    }
}

extension WatchRelay: WCSessionDelegate {
    nonisolated func session(_ session: WCSession,
                             activationDidCompleteWith state: WCSessionActivationState,
                             error: Error?) {
        let errStr = error?.localizedDescription ?? "none"
        Self.diag("activationDidCompleteWith: state=\(state.rawValue) err=\(errStr) paired=\(session.isPaired) watchAppInstalled=\(session.isWatchAppInstalled) reachable=\(session.isReachable)")
        Task { @MainActor in
            self.isPaired = session.isPaired
            self.isWatchReachable = session.isWatchAppInstalled && session.isReachable
        }
    }

    nonisolated func sessionDidBecomeInactive(_ session: WCSession) {}

    nonisolated func sessionDidDeactivate(_ session: WCSession) {
        // Reactivate so a switched-to watch keeps working.
        WCSession.default.activate()
    }

    nonisolated func sessionReachabilityDidChange(_ session: WCSession) {
        Self.diag("sessionReachabilityDidChange: reachable=\(session.isReachable)")
        Task { @MainActor in
            self.isWatchReachable =
                session.isWatchAppInstalled && session.isReachable
        }
    }

    /// A paste picked on the watch: store it and fan it out to this device's
    /// own peers, which is how it reaches the Mac and Android.
    nonisolated func session(_ session: WCSession,
                             didReceiveMessage message: [String: Any]) {
        Task { @MainActor in WatchRelay.acceptFromWatch(message) }
    }

    nonisolated func session(_ session: WCSession,
                             didReceiveUserInfo userInfo: [String: Any] = [:]) {
        Task { @MainActor in WatchRelay.acceptFromWatch(userInfo) }
    }

    @MainActor
    static func acceptFromWatch(_ json: [String: Any]) {
        Self.diag("acceptFromWatch: \(json.keys)")
        guard let hash = json["hash"] as? String else { return }
        let text = json["text"] as? String
        let url = json["url"] as? String
        let html = json["html"] as? String
        let color = json["color"] as? String
        guard text != nil || url != nil || html != nil || color != nil else { return }
        let searchContent = (json["pasteSearchContent"] as? String) ?? text ?? url ?? html ?? ""

        let item = PasteItem(
            hash: hash,
            size: (json["size"] as? Int64) ?? 0,
            extraInfo: [:],
            text: text,
            url: url,
            html: html,
            color: color
        )
        let data = PasteData(
            id: (json["id"] as? Int64) ?? Int64(Date().timeIntervalSince1970 * 1000),
            appInstanceId: (json["appInstanceId"] as? String) ?? "",
            favorite: (json["favorite"] as? Bool) ?? false,
            pasteAppearItem: item,
            pasteType: PasteType(rawValue: (json["pasteType"] as? Int) ?? -1) ?? .invalid,
            source: (json["source"] as? String) ?? "Watch",
            size: (json["size"] as? Int64) ?? 0,
            hash: hash,
            createTime: (json["createTime"] as? Int64) ?? Int64(Date().timeIntervalSince1970 * 1000),
            pasteSearchContent: searchContent,
            pasteState: 1,
            remote: true
        )
        PasteStore.shared.add(data)
        PasteRelay.shared.forward(data, originId: data.appInstanceId)
        #if canImport(UIKit) && !os(watchOS)
        IOSPasteboardService.shared.ignoreNextChange()
        if let str = item.text ?? item.url ?? item.html {
            UIPasteboard.general.string = str
        }
        #endif
        Self.diag("acceptFromWatch: added to store and written to UIPasteboard text=\(text ?? "")")
    }
}
