import SwiftUI
import AppKit

// MARK: - PasteboardContentView, mirrors com.crosspaste.ui.paste.side.SidePasteboardContentViewKt
// Spacing follows SideSearchInputViewKt: outer padding large(18)/large2X(20),
// inner gaps small(14)/small2X(12)/tiny(8)/tiny2X(6), corner radius tiny(8).


struct PasteboardContentView: View {
    let scheme: ColorScheme
    @StateObject private var store = PasteStore.shared
    @StateObject private var config = ConfigStore.shared
    @State private var query: String = ""

    private var filtered: [PasteData] {
        var items = store.items
        if !query.isEmpty {
            items = items.filter {
                ($0.pasteSearchContent ?? "").localizedCaseInsensitiveContains(query)
            }
        }
        return items
    }

    var body: some View {
        VStack(spacing: 0) {
            header
            Divider().overlay(Color.outlineVariant(scheme))
            typeFilter
            Divider().overlay(Color.outlineVariant(scheme))
            list
        }
    }

    private var header: some View {
        HStack(spacing: Spacing.small2X) {
            Image(systemName: "magnifyingglass")
                .font(.system(size: 13, weight: .regular))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
            TextField(L10n.searchPasteboard, text: $query)
                .textFieldStyle(.plain)
                .font(AppFont.generalBody(scheme))
            if !query.isEmpty {
                Button {
                    query = ""
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 12))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                .buttonStyle(.plain)
            }
            Toggle("", isOn: Binding(
                get: { config.config.enablePasteboardListening },
                set: { config.update(\.enablePasteboardListening, $0) }
            ))
            .toggleStyle(.switch)
            .labelsHidden()
            .controlSize(.small)
            Text(L10n.pasteboardListening)
                .font(AppFont.propertyText(scheme))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
                .lineLimit(1)
                .minimumScaleFactor(0.8)
        }
        .padding(.horizontal, Spacing.large2X)
        .frame(height: Layout.sideSearchTopBarHeight)
        .background(Color.topBackground(scheme))
    }

    private var typeFilter: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: Spacing.small2X) {
                FilterChip(title: L10n.allTypes, isSelected: store.selectedType == nil, scheme: scheme) {
                    store.selectedType = nil
                    store.reload()
                }
                ForEach(PasteType.allCases, id: \.self) { type in
                    if type != .invalid {
                        FilterChip(title: type.displayName, isSelected: store.selectedType == type, scheme: scheme) {
                            store.selectedType = type
                            store.reload()
                        }
                    }
                }
            }
            .padding(.horizontal, Spacing.large2X)
        }
        .padding(.vertical, Spacing.small)
    }

    private var list: some View {
        Group {
            if filtered.isEmpty {
                emptyState
            } else {
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(filtered) { item in
                            PasteCard(item: item, scheme: scheme)
                            Divider().overlay(Color.outlineVariant(scheme).opacity(0.6))
                        }
                    }
                }
            }
        }
    }

    private var emptyState: some View {
        VStack(spacing: Spacing.small) {
            Image(systemName: "clipboard")
                .font(.system(size: 32))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
            Text(L10n.noPasteboardActivity)
                .font(AppFont.emptyScreenTips(scheme))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

private struct FilterChip: View {
    let title: String
    let isSelected: Bool
    let scheme: ColorScheme
    let action: () -> Void

    var body: some View {
        Text(title)
            .font(AppFont.propertyText(scheme))
            .foregroundStyle(isSelected ? Color.onPrimaryContainer(scheme) : Color.onSurfaceVariant(scheme))
            .lineLimit(1)
            .padding(.horizontal, Spacing.small)
            .padding(.vertical, Spacing.tiny2X)
            .background(
                Capsule().fill(isSelected ? Color.primaryContainer(scheme) : Color.surfaceVariant(scheme))
            )
            .contentShape(Capsule())
            .onTapGesture(perform: action)
    }
}

private struct PasteCard: View {
    let item: PasteData
    let scheme: ColorScheme
    @State private var isHovered = false
    @State private var justCopied = false

    var body: some View {
        HStack(alignment: .top, spacing: Spacing.small) {
            icon
            VStack(alignment: .leading, spacing: Spacing.tiny2X) {
                Text(title)
                    .font(AppFont.detailPasteText(scheme))
                    .foregroundStyle(Color.onSurface(scheme))
                    .lineLimit(2)
                Text(meta)
                    .font(AppFont.sidePasteTime(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                    .lineLimit(1)
            }
            Spacer(minLength: Spacing.tiny)
            if justCopied {
                Text(L10n.copied)
                    .font(AppFont.sidePasteTime(scheme))
                    .foregroundStyle(SemanticColorGroup.success(scheme).color)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 2)
                    .background(SemanticColorGroup.success(scheme).color.opacity(0.12))
                    .clipShape(Capsule())
            } else if item.favorite {
                Image(systemName: "star.fill")
                    .font(.system(size: 10))
                    .foregroundStyle(Color.important(scheme))
            }
            if isHovered {
                Button {
                    shareViaAirDropOrPicker()
                } label: {
                    Image(systemName: "square.and.arrow.up")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                        .frame(width: 24, height: 24)
                        .background(Color.surfaceVariant(scheme))
                        .clipShape(RoundedRectangle(cornerRadius: CornerRadius.tiny, style: .continuous))
                }
                .buttonStyle(.plain)
                .help(L10n.shareOrAirDrop)
            }
        }
        .padding(.horizontal, Spacing.large2X)
        .padding(.vertical, Spacing.small)
        .background(isHovered ? Color.surfaceContainerLow(scheme) : Color.clear)
        .contentShape(Rectangle())
        .onHover { isHovered = $0 }
        .contextMenu {
            Button {
                PasteboardService.shared.writeToClipboard(item.pasteAppearItem)
            } label: {
                Label(L10n.pasteAction, systemImage: "doc.on.clipboard")
            }
            Button {
                shareViaAirDropOrPicker()
            } label: {
                Label(L10n.shareOrAirDrop, systemImage: "square.and.arrow.up")
            }
        }
        .onTapGesture {
            PasteboardService.shared.writeToClipboard(item.pasteAppearItem)
            withAnimation(.easeInOut(duration: 0.2)) {
                justCopied = true
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) {
                withAnimation(.easeInOut(duration: 0.2)) {
                    justCopied = false
                }
            }
        }
    }

    private func shareViaAirDropOrPicker() {
        var shareItems: [Any] = []
        if item.type == .image, let url = item.pasteAppearItem.firstFileURL {
            shareItems.append(url)
        } else if let u = item.pasteAppearItem.url, let url = URL(string: u) {
            shareItems.append(url)
        } else if let text = item.pasteAppearItem.text ?? item.pasteSearchContent {
            shareItems.append(text)
        }
        guard !shareItems.isEmpty else { return }
        if let airDrop = NSSharingService(named: .sendViaAirDrop), airDrop.canPerform(withItems: shareItems) {
            airDrop.perform(withItems: shareItems)
        } else if let win = NSApp.keyWindow, let view = win.contentView {
            let picker = NSSharingServicePicker(items: shareItems)
            picker.show(relativeTo: .zero, of: view, preferredEdge: .minY)
        }
    }

    private var icon: some View {
        ZStack {
            RoundedRectangle(cornerRadius: CornerRadius.small3X, style: .continuous)
                .fill(iconColor.bgColor)
                .frame(width: 32, height: 32)
            if item.type == .image, let url = item.pasteAppearItem.firstFileURL,
               let nsImage = NSImage(contentsOf: url) {
                // Real thumbnail for image pastes, mirrors SidePasteItemViewKt.
                Image(nsImage: nsImage)
                    .resizable()
                    .aspectRatio(contentMode: .fill)
                    .frame(width: 32, height: 32)
                    .clipShape(RoundedRectangle(cornerRadius: CornerRadius.small3X, style: .continuous))
            } else {
                Image(systemName: item.type.icon)
                    .font(.system(size: 14, weight: .medium))
                    .foregroundStyle(iconColor.color)
            }
        }
    }

    private var iconColor: IconColor {
        switch item.type {
        case .text: return IconColor.blue(scheme)
        case .url: return IconColor.cyan(scheme)
        case .html: return IconColor.indigo(scheme)
        case .file: return IconColor.amber(scheme)
        case .image: return IconColor.green(scheme)
        case .rtf: return IconColor.purple(scheme)
        case .color: return IconColor.rose(scheme)
        case .invalid: return IconColor.neutral(scheme)
        }
    }

    private var title: String {
        if let t = item.pasteAppearItem.text { return t }
        if let u = item.pasteAppearItem.url { return u }
        if let h = item.pasteAppearItem.html { return h }
        if let c = item.pasteAppearItem.color { return c }
        return item.type.displayName
    }

    private var meta: String {
        let app = item.source.isEmpty ? L10n.unknownSource : item.source
        return "\(app) · \(item.type.displayName) · \(ByteCountFormatter.string(fromByteCount: item.size, countStyle: .file))"
    }
}

