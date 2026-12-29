import SwiftUI

// MARK: - Devices screen, mirrors com.crosspaste.ui.devices.DevicesContentViewKt

struct DevicesContentView: View {
    let scheme: ColorScheme
    @StateObject private var bonjour = BonjourService.shared
    @StateObject private var server = SyncServer.shared
    @StateObject private var pairing = PairingClient.shared
    @State private var pushing = false
    @State private var pushResult: String?
    @State private var showLog = false
    @State private var logText = ""
    @ObservedObject private var pairingCode = PairingCode.shared



    // Amber reads at 2.1:1 on white, which is invisible in light mode.
    // A deep amber keeps the warning hue and stays above 4.5:1.
    private var warningText: Color {
        scheme == .dark ? Color(hex: "#FBBF24") : Color(hex: "#B45309")
    }

    var body: some View {
        VStack(spacing: 0) {
            header
            Divider().overlay(Color.outlineVariant(scheme))
            if showLog { logPanel }
            if bonjour.discovered.isEmpty {
                emptyState
            } else {
                list
            }
        }
    }

    /// The code this device shows. A peer pairs by typing it on their side,
    /// so both devices confirm: you read theirs, they read yours.
    private var localPairingPanel: some View {
        HStack(spacing: Spacing.small2X) {
            VStack(alignment: .leading, spacing: 2) {
                Text(L10n.yourPairingCode)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                Text(pairingCode.current)
                    .font(.system(size: 24, weight: .semibold, design: .monospaced))
                    .foregroundStyle(Color.onSurface(scheme))
                    .textSelection(.enabled)
            }
            Spacer(minLength: 0)
            Button {
                PairingCode.shared.rotate()
            } label: {
                Label(L10n.rotateCode, systemImage: "arrow.triangle.2.circlepath")
                    .font(AppFont.propertyText(scheme))
            }
            .buttonStyle(.bordered)
            .controlSize(.small)
            .help(L10n.rotateCode)
        }
        .padding(Spacing.medium)
        .background(Color.surfaceContainerLow(scheme))
        .clipShape(RoundedRectangle(cornerRadius: CornerRadius.small2X, style: .continuous))
        .padding(.horizontal, Spacing.large2X)
    }

    private var logPanel: some View {
        VStack(alignment: .leading, spacing: Spacing.tiny) {
            HStack {
                Text(L10n.diagnosticLog)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurface(scheme))
                Spacer()
                Button(L10n.copyReport) {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(DiagLog.recent(limit: 300), forType: .string)
                }
                .buttonStyle(.borderless)
                .controlSize(.small)
                Button(L10n.clearLog) {
                    DiagLog.clear()
                    logText = ""
                }
                .buttonStyle(.borderless)
                .controlSize(.small)
            }
            ScrollView {
                Text(logText.isEmpty ? "—" : logText)
                    .font(.system(size: 11, design: .monospaced))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                    .textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxHeight: 180)
        }
        .padding(Spacing.medium)
        .background(Color.surfaceContainerLow(scheme))
    }

    private var header: some View {
        VStack(spacing: Spacing.tiny2X) {
            HStack {
                Text(L10n.devices)
                    .font(AppFont.settingsItemTitle(scheme))
                    .foregroundStyle(Color.onSurface(scheme))
                Spacer()
                HStack(spacing: Spacing.tiny) {
                    Circle()
                        .fill(server.isRunning ? SemanticColorGroup.success(scheme).color : SemanticColorGroup.neutral(scheme).color)
                        .frame(width: 8, height: 8)
                    Text(server.isRunning ? (L10n.listeningOn + " " + String(server.port)) : L10n.stopped)
                        .font(AppFont.propertyText(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                Button {
                    server.restart(preferredPort: ConfigStore.shared.config.port)
                    bonjour.startBrowsing()
                } label: {
                    Image(systemName: "arrow.clockwise")
                }
                .buttonStyle(.borderless)
                .help(L10n.restartSync)
                Button {
                    logText = DiagLog.recent(limit: 300)
                    showLog.toggle()
                } label: {
                    Image(systemName: "doc.text.magnifyingglass")
                }
                .buttonStyle(.borderless)
                .help(L10n.viewLog)
            }
            HStack(spacing: Spacing.small2X) {
                Text(L10n.thisDevice + ": " + DeviceIdentity.deviceName)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                Spacer()
                Text("mDNS: " + (bonjour.isAdvertising ? L10n.mdnsAdvertising : (bonjour.advertiseError ?? L10n.mdnsNotStarted)))
                    .font(AppFont.numberText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
            }
            localPairingPanel
            Group {
                if bonjour.discovered.isEmpty {
                    VStack(spacing: Spacing.small) {
                        Image(systemName: "wifi.exclamationmark")
                            .font(.system(size: 28))
                            .foregroundStyle(warningText)
                        Text(L10n.noDevicesFound)
                            .font(AppFont.settingsItemTitle(scheme))
                            .foregroundStyle(Color.onSurface(scheme))
                        Text(L10n.discoveryHint)
                            .font(AppFont.propertyText(scheme))
                            .foregroundStyle(Color.onSurfaceVariant(scheme))
                            .multilineTextAlignment(.center)
                            .frame(maxWidth: 380)
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    Text(L10n.browsing + " _crosspasteService._tcp … " + L10n.foundCount + " " + String(bonjour.discovered.count))
                        .font(AppFont.propertyText(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                        .padding(.horizontal, Spacing.large2X)
                }
            }
            .padding(.horizontal, Spacing.large2X)
            if let pushResult {
                Text(pushResult)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(SemanticColorGroup.success(scheme).color)
            }
        }
        .padding(.horizontal, Spacing.medium)
        .padding(.vertical, Spacing.small)
        .background(Color.topBackground(scheme))
    }

    private var list: some View {
        ScrollView {
            LazyVStack(spacing: Spacing.small) {
                ForEach(bonjour.discovered) { device in
                    DeviceCard(device: device, scheme: scheme, pairing: pairing)
                }
            }
            .padding(Spacing.medium)
        }
    }

    private var emptyState: some View {
        VStack(spacing: Spacing.medium) {
            Image(systemName: "display.2")
                .font(.system(size: 40))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
            Text(L10n.noConnectedDevices)
                .font(AppFont.emptyScreenTips(scheme))
                .foregroundStyle(Color.onSurfaceVariant(scheme))

            // Discovery can fail for reasons outside this app (router multicast
            // isolation, a sleeping peer, a dead mDNS daemon). A peer we have
            // already paired with is still reachable at its last known address,
            // so offer it directly instead of leaving the user stuck.
            if !KnownPeers.all.isEmpty {
                Text(L10n.pairedDevices)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                    .padding(.top, Spacing.small)
                ForEach(KnownPeers.all, id: \.deviceId) { peer in
                    Button {
                        pushLatestPaste(to: peer.host, port: peer.port)
                    } label: {
                        HStack(spacing: Spacing.small) {
                            Image(systemName: "arrow.right.circle")
                            Text(peer.host + ":" + String(peer.port))
                                .font(AppFont.propertyText(scheme))
                            Spacer(minLength: 0)
                            Text(L10n.sendLatestPaste)
                                .font(AppFont.propertyText(scheme))
                        }
                        .padding(.horizontal, Spacing.medium)
                        .padding(.vertical, Spacing.small)
                        .background(Color.surfaceContainerLow(scheme))
                        .clipShape(RoundedRectangle(cornerRadius: CornerRadius.small2X, style: .continuous))
                    }
                    .buttonStyle(.borderless)
                    .frame(maxWidth: 420)
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

/// Sends the newest local paste to a peer we already know, used when
/// discovery has not turned the device up yet.
private func pushLatestPaste(to host: String, port: Int) {
    Task { @MainActor in
        guard let latest = PasteStore.shared.items.first else { return }
        try? await SyncClient.pushPaste(latest, host: host, port: port)
    }
}

private struct DeviceCard: View {
    let device: BonjourService.DiscoveredDevice
    let scheme: ColorScheme
    @ObservedObject var pairing: PairingClient
    /// Push outcomes for this and every other peer, so a copy that never
    /// arrived is visible on the device it was meant for.
    @ObservedObject private var health = SyncHealth.shared
    @State private var sasCode: String = ""

    @State private var pushing = false
    @State private var pairingInProgress = false
    @State private var diagnosing = false
    @State private var diagReport: String?
    @State private var lastResult: String?

    private var host: String {
        device.resolvedHost ?? device.endpoint.endpointInfo.pickBestHost() ?? "127.0.0.1"
    }

    /// The same key the relay records problems under. Discovery may report a
    /// fresher address than the stored row the push used, so matching on host
    /// would hide the warning exactly when the row has gone stale.
    private var peerIdentity: String {
        let appInstanceId = device.endpoint.appInfo.appInstanceId
        if !appInstanceId.isEmpty { return appInstanceId }
        let deviceId = device.endpoint.endpointInfo.deviceId
        return deviceId.isEmpty ? host : deviceId
    }

    /// Whether *this* peer already has a usable credential. `PairingClient.status`
    /// is a single app-wide singleton: it only records whether a pairing was
    /// attempted in this session and resets to "Not paired" on every launch,
    /// even when KnownPeers still holds a perfectly valid token. Gating Send
    /// on that global flag greyed out a healthy, reachable device and left the
    /// "last copy not delivered" warning with no way to retry it by hand.
    private var peerHasCredential: Bool {
        KnownPeers.all.contains { peer in
            (peer.deviceId == peerIdentity
                || peer.appInstanceId == peerIdentity
                || peer.host == host)
                && (peer.peerToken?.isEmpty == false)
        }
    }

    private var port: Int {
        // The port the peer advertises, not the ephemeral local port of the
        // connection we happened to open.
        device.endpoint.endpointInfo.port
    }

    var body: some View {
        VStack(alignment: .leading, spacing: Spacing.small) {
            HStack(spacing: Spacing.small2X) {
                Image(systemName: iconName(for: device.endpoint.endpointInfo.platform.name))
                    .font(.system(size: 20))
                    .foregroundStyle(IconColor.blue(scheme).color)
                    .frame(width: 40, height: 40)
                    .background(IconColor.blue(scheme).bgColor)
                    .clipShape(RoundedRectangle(cornerRadius: CornerRadius.small2X, style: .continuous))
                VStack(alignment: .leading, spacing: 2) {
                    Text(device.endpoint.endpointInfo.deviceName)
                        .font(AppFont.sidePasteTitle(scheme))
                    Text(device.endpoint.endpointInfo.platform.name + " · " + device.endpoint.endpointInfo.platform.arch + " · " + host + ":" + String(port))
                        .font(AppFont.sidePasteTime(scheme))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                        .lineLimit(1)
                }
                Spacer(minLength: 0)
                Circle()
                    .fill(health.problems[peerIdentity] == nil
                          ? SemanticColorGroup.success(scheme).color
                          : SemanticColorGroup.warning(scheme).color)
                    .frame(width: 8, height: 8)
            }

            // A peer that refuses our pushes has no record of this device, and
            // nothing else in the UI says so: the copy simply never shows up on
            // the other side. Say it where the device is listed.
            if let problem = health.problems[peerIdentity] {
                Label(problem == .notPaired ? L10n.syncNotPairedHere : L10n.syncUnreachable,
                      systemImage: "exclamationmark.triangle.fill")
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(SemanticColorGroup.warning(scheme).color)
            }

            HStack(spacing: Spacing.small) {
                TextField(L10n.pairingCodePlaceholder, text: $sasCode)
                    .textFieldStyle(.roundedBorder)
                    .frame(width: 110)
                PairButton(sasCode: sasCode, pairing: pairing, host: host, port: port,
                           peerAppInstanceId: device.endpoint.appInfo.appInstanceId,
                           peerDeviceId: device.endpoint.endpointInfo.deviceId,
                           isPaired: peerHasCredential
                               && health.problems[peerIdentity] != .notPaired,
                           isPairing: $pairingInProgress,
                           onResult: { lastResult = $0 },
                           scheme: scheme)

                Button {
                    runDiagnostics()
                } label: {
                    Label(diagnosing ? L10n.diagnosing : L10n.diagnose,
                          systemImage: "stethoscope")
                        .font(AppFont.propertyText(scheme))
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .disabled(diagnosing)

                Button {
                    pushLatestPaste()
                } label: {
                    Label(pushing ? L10n.sending : L10n.sendLatestPaste, systemImage: "paperplane")
                        .font(AppFont.propertyText(scheme))
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .disabled(pushing || !peerHasCredential)

                Spacer(minLength: 0)
            }

            // Pairing and manual push outcomes both land here. Previously a
            // failed /sync/trust was swallowed in PairButton's catch, so
            // clicking Pair on an unreachable peer looked like a dead button.
            if let lastResult {
                Text(lastResult)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
            }

            if let diagReport {
                VStack(alignment: .leading, spacing: Spacing.tiny) {
                    HStack {
                        Text(L10n.diagnose)
                            .font(AppFont.propertyText(scheme))
                            .foregroundStyle(Color.onSurface(scheme))
                        Spacer()
                        Button(L10n.copyReport) {
                            NSPasteboard.general.clearContents()
                            NSPasteboard.general.setString(
                                diagReport + "\n\n" + DiagLog.recent(limit: 100), forType: .string)
                        }
                        .buttonStyle(.borderless)
                        .controlSize(.small)
                    }
                    Text(diagReport)
                        .font(.system(size: 11, design: .monospaced))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                        .textSelection(.enabled)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                .padding(Spacing.small)
                .background(Color.surfaceContainerHighest(scheme))
                .clipShape(RoundedRectangle(cornerRadius: CornerRadius.small2X, style: .continuous))
            }
        }
        .padding(Spacing.small2X)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Color.surfaceContainerLow(scheme))
        .clipShape(RoundedRectangle(cornerRadius: CornerRadius.small2X, style: .continuous))
    }

    private func iconName(for platform: String) -> String {
        switch platform {
        case "Macos": return "desktopcomputer"
        case "Windows": return "pc"
        case "Linux": return "terminal"
        case "iPhone": return "iphone"
        case "iPad": return "ipad"
        case "Android": return "android"
        default: return "display"
        }
    }


    private func runDiagnostics() {
        diagnosing = true
        diagReport = nil
        DiagLog.write("DIAG", "UI diagnose requested \(host):\(port)")
        Task {
            let report = await NetDiagnostics.report(host: host, preferredPort: port)
            await MainActor.run {
                diagnosing = false
                diagReport = report
            }
        }
    }

    private func pushLatestPaste() {
        guard let latest = PasteStore.shared.items.first else {
            lastResult = L10n.nothingToSend
            return
        }
        pushing = true
        lastResult = nil
        Task {
            do {
                try await SyncClient.pushPaste(latest, host: host, port: port)
                await MainActor.run {
                    pushing = false
                    lastResult = L10n.sent
                    // A successful retry proves this peer is reachable again.
                    // Clear the warning that made the user come here.
                    SyncHealth.shared.clear(identity: peerIdentity)
                }
            } catch {
                await MainActor.run {
                    pushing = false
                    lastResult = error.localizedDescription
                    // Keep the card honest when the manual retry fails too,
                    // and distinguish "does not trust us" from "not reachable".
                    if case SyncError.notPaired = error {
                        SyncHealth.shared.record(.notPaired, identity: peerIdentity)
                    } else {
                        SyncHealth.shared.record(.unreachable, identity: peerIdentity)
                    }
                }
            }
        }
    }
}


// MARK: - Share screen, mirrors com.crosspaste.ui.Share + ShareContentViewKt

struct ShareContentView: View {
    let scheme: ColorScheme

    var body: some View {
        VStack(spacing: Spacing.large) {
            Image(systemName: "square.and.arrow.up")
                .font(.system(size: 40))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
            Text(L10n.share)
                .font(AppFont.emptyScreenTips(scheme))
                .foregroundStyle(Color.onSurface(scheme))
            Text(Brand.homepage)
                .font(AppFont.pasteText(scheme))
                .foregroundStyle(Color.important(scheme))
                .textSelection(.enabled)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

// MARK: - About screen, mirrors com.crosspaste.ui.About + AboutContentViewKt

struct AboutContentView: View {
    let scheme: ColorScheme
    @StateObject private var theme = ThemeStore.shared
    @Environment(\.openURL) private var openURL
    @State private var update: UpdateInfo?
    @State private var checking = false

    var body: some View {
        ScrollView {
            VStack(spacing: Spacing.medium) {
                Image(systemName: "appclip")
                    .font(.system(size: 56))
                    .foregroundStyle(Color.important(scheme))
                Text(Brand.name)
                    .font(.system(size: 22, weight: .semibold))
                Text(L10n.version + " \(Brand.versionString)")
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                Text("\(L10n.author) \(Brand.author)")
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurface(scheme))
                Text(Brand.copyright)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                Text(Brand.tagline)
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                    .multilineTextAlignment(.center)
                    .padding(.horizontal, Spacing.xLarge)

                updateSection
            }
            .frame(maxWidth: .infinity)
            .padding(.vertical, Spacing.xLarge)
        }
    }

    @ViewBuilder private var updateSection: some View {
        VStack(spacing: Spacing.small) {
            if let update {
                Text(updateStatusText(update))
                    .font(AppFont.propertyText(scheme))
                    .foregroundStyle(update.available
                        ? Color.primary(scheme) : Color.onSurfaceVariant(scheme))
            }
            HStack(spacing: Spacing.small) {
                Button(action: runCheck) {
                    if checking {
                        ProgressView().controlSize(.small)
                    } else {
                        Text(L10n.menuCheckUpdates)
                    }
                }
                .disabled(checking)
                if let update, update.available {
                    Button(L10n.updateDownload) {
                        if let url = URL(string: update.releaseUrl) {
                            openURL(url)
                        }
                    }
                }
            }
            .buttonStyle(.borderedProminent)
            .controlSize(.regular)
        }
        .padding(.top, Spacing.small)
    }

    private func updateStatusText(_ info: UpdateInfo) -> String {
        if info.available { return L10n.updateFound(Brand.version, info.version) }
        if info.checked { return L10n.updateLatest }
        return L10n.updateFailed
    }

    private func runCheck() {
        checking = true
        Task { @MainActor in
            update = await UpdateChecker.check()
            checking = false
        }
    }
}

// MARK: - Pair button, keeps the SAS input + action in one small type-checked view

private struct PairButton: View {
    let sasCode: String
    @ObservedObject var pairing: PairingClient
    let host: String
    let port: Int
    let peerAppInstanceId: String
    let peerDeviceId: String
    /// This peer's own credential, not the app-wide PairingClient status.
    /// A global "Trusted" used to disable pairing on every other device too.
    let isPaired: Bool
    @Binding var isPairing: Bool
    let onResult: (String?) -> Void
    let scheme: ColorScheme

    var body: some View {
        Button {
            isPairing = true
            onResult(nil)
            Task {
                do {
                    try await pairing.trust(
                        host: host, port: port, token: sasCode,
                        peerAppInstanceId: peerAppInstanceId,
                        peerDeviceId: peerDeviceId)
                    await MainActor.run {
                        isPairing = false
                        onResult(L10n.paired)
                    }
                } catch {
                    // PairingClient records the concrete URLError explanation
                    // (timeout vs refused vs HTTP status) in lastError; show it
                    // so the card tells the user *why* it failed.
                    let detail = pairing.lastError ?? L10n.pairUnreachable
                    await MainActor.run {
                        isPairing = false
                        onResult(detail)
                    }
                }
            }
        } label: {
            Label(isPairing ? L10n.pairing : L10n.pair, systemImage: "key")
                .font(AppFont.propertyText(scheme))
        }
        .buttonStyle(.bordered)
        .controlSize(.small)
        .disabled(sasCode.count != 6 || isPaired || isPairing)
    }
}
