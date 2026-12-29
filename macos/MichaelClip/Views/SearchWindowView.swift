import SwiftUI

// MARK: - SearchWindow, mirrors com.crosspaste.ui.SearchWindowKt
// Window height comes from AppConfig.searchWindowHeight (default 332), clamped to
// DesktopAppSize.MIN_SEARCH_WINDOW_HEIGHT..MAX_SEARCH_WINDOW_HEIGHT (200..420).

@MainActor
final class SearchWindowModel: ObservableObject {
    static let shared = SearchWindowModel()

    @Published var query: String = ""
    @Published var selectedIndex: Int = 0
    @Published var results: [PasteData] = []
    @Published var isVisible: Bool = false

    var height: CGFloat {
        CGFloat(ConfigStore.shared.config.searchWindowHeight)
    }

    func show() {
        isVisible = true
        refresh()
    }

    func hide() {
        isVisible = false
        query = ""
        selectedIndex = 0
    }

    func refresh() {
        let all = PasteStore.shared.items
        if query.trimmingCharacters(in: .whitespaces).isEmpty {
            results = all
        } else {
            let terms = query.lowercased().split(separator: " ").map(String.init)
            results = all.filter { item in
                let hay = (item.pasteSearchContent ?? "").lowercased()
                return terms.allSatisfy { hay.contains($0) }
            }
        }
        selectedIndex = min(selectedIndex, max(results.count - 1, 0))
    }

    func moveSelection(_ delta: Int) {
        guard !results.isEmpty else { return }
        selectedIndex = max(0, min(results.count - 1, selectedIndex + delta))
    }

    func pasteSelected() {
        guard results.indices.contains(selectedIndex) else { return }
        let item = results[selectedIndex]
        PasteboardService.shared.write(item)
        hide()
    }
}

// MARK: - The window content, mirrors QuickPasteView

struct SearchWindowContent: View {
    @StateObject private var model = SearchWindowModel.shared
    @StateObject private var theme = ThemeStore.shared
    @Environment(\.colorScheme) private var colorScheme

    private var scheme: ColorScheme { theme.colorScheme ?? colorScheme }

    var body: some View {
        VStack(spacing: 0) {
            searchBar
            Divider().overlay(Color.outlineVariant(scheme))
            resultList
        }
        .frame(minWidth: 640, minHeight: CGFloat(Layout.minSearchWindowHeight))
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        // A floating palette is navigation chrome, so it can be glass end to
        // end. The row text keeps its own opaque foreground styling.
        .navigationGlass(Color.searchBackground(scheme),
                         in: RoundedRectangle(cornerRadius: CornerRadius.xLarge, style: .continuous))
        .clipShape(RoundedRectangle(cornerRadius: CornerRadius.xLarge, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: CornerRadius.xLarge, style: .continuous)
                .strokeBorder(Color.outlineVariant(scheme), lineWidth: 1)
        )
        .environment(\.colorScheme, scheme)
    }

    private var searchBar: some View {
        HStack(spacing: Spacing.small) {
            Image(systemName: "magnifyingglass")
                .foregroundStyle(Color.onSurfaceVariant(scheme))
            TextField("search_pasteboard", text: $model.query)
                .textFieldStyle(.plain)
                .font(AppFont.generalBody(scheme))
                .onSubmit { model.pasteSelected() }
            if !model.query.isEmpty {
                Button {
                    model.query = ""
                    model.refresh()
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .foregroundStyle(Color.onSurfaceVariant(scheme))
                }
                .buttonStyle(.plain)
            }
            Text("\(model.results.count)")
                .font(AppFont.propertyText(scheme))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
        }
        .padding(.horizontal, Spacing.medium)
        .frame(height: 44)
    }

    private var resultList: some View {
        ScrollView {
            LazyVStack(spacing: 0) {
                ForEach(Array(model.results.enumerated()), id: \.element.id) { index, item in
                    PasteRow(item: item, isSelected: index == model.selectedIndex, scheme: scheme)
                        .onTapGesture {
                            model.selectedIndex = index
                        }
                        .onTapGesture(count: 2) {
                            model.selectedIndex = index
                            model.pasteSelected()
                        }
                    Divider().overlay(Color.outlineVariant(scheme).opacity(0.5))
                }
            }
        }
        .onChange(of: model.query) { model.refresh() }
    }
}

// MARK: - Row, mirrors SidePasteItemViewKt

struct PasteRow: View {
    let item: PasteData
    let isSelected: Bool
    let scheme: ColorScheme

    var body: some View {
        HStack(spacing: Spacing.small2X) {
            typeIcon
            VStack(alignment: .leading, spacing: Spacing.tiny4X) {
                Text(title)
                    .font(AppFont.sidePasteTitle(scheme))
                    .foregroundStyle(Color.onSurface(scheme))
                    .lineLimit(1)
                Text(subtitle)
                    .font(AppFont.sidePasteTime(scheme))
                    .foregroundStyle(Color.onSurfaceVariant(scheme))
                    .lineLimit(1)
            }
            Spacer(minLength: 0)
            if item.favorite {
                Image(systemName: "star.fill")
                    .font(.system(size: 11))
                    .foregroundStyle(Color.important(scheme))
            }
            Text(item.date, style: .time)
                .font(AppFont.sidePasteTime(scheme))
                .foregroundStyle(Color.onSurfaceVariant(scheme))
        }
        .padding(.horizontal, Spacing.medium)
        .padding(.vertical, Spacing.small)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(isSelected ? Color.selectedMenuBackground(scheme) : Color.clear)
        .contentShape(Rectangle())
    }

    private var typeIcon: some View {
        ZStack {
            RoundedRectangle(cornerRadius: CornerRadius.tiny2X, style: .continuous)
                .fill(iconColor.bgColor)
                .frame(width: 32, height: 32)
            Image(systemName: item.type.icon)
                .font(.system(size: 14, weight: .medium))
                .foregroundStyle(iconColor.color)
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
        if let text = item.pasteAppearItem.text { return text }
        if let url = item.pasteAppearItem.url { return url }
        if let html = item.pasteAppearItem.html { return html }
        if let color = item.pasteAppearItem.color { return color }
        return item.type.displayName
    }

    private var subtitle: String {
        let app = item.source.isEmpty ? "unknown" : item.source
        return "\(app) · \(item.type.displayName) · \(ByteCountFormatter.string(fromByteCount: item.size, countStyle: .file))"
    }
}


