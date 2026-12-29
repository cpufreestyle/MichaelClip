import SwiftUI
import AppKit

// MARK: - Main window content, mirrors com.crosspaste.ui.CrossPasteMainWindowContentKt
// Layout follows DesktopScreenProvider.DesktopScreenLayout with the sizes from
// DesktopAppSize.createAppSizeValue: mainWindowSize 700x600, mainMenuSize 160x700
// (side menu width), mainContentSize 440x700 (content width).

@MainActor
final class MainWindowModel: ObservableObject {
    static let shared = MainWindowModel()

    enum Screen: String, CaseIterable, Identifiable {
        case pasteboard = "pasteboard"
        case devices = "devices"
        case settings = "settings"
        case share = "share"
        case about = "about"

        var id: String { rawValue }

        var title: String {
            switch self {
            case .pasteboard: return L10n.pasteboard
            case .devices: return L10n.devices
            case .settings: return L10n.settings
            case .share: return L10n.share
            case .about: return L10n.about
            }
        }

        var icon: String {
            switch self {
            case .pasteboard: return "list.bullet.rectangle"
            case .devices: return "display.2"
            case .settings: return "gear"
            case .share: return "square.and.arrow.up"
            case .about: return "info.circle"
            }
        }
    }

    @Published var screen: Screen = .pasteboard
    @Published var searchQuery: String = ""

    func select(_ s: Screen) {
        screen = s
        // Settings needs a wider window; the list screens are fine at 700pt.
        Task { @MainActor in
            AppDelegate.shared?.applyWindowWidth(for: s)
        }
    }

}

struct MainWindowContent: View {
    @StateObject private var model = MainWindowModel.shared
    @StateObject private var theme = ThemeStore.shared
    @Environment(\.colorScheme) private var colorScheme

    private var scheme: ColorScheme { theme.colorScheme ?? colorScheme }

    var body: some View {
        HStack(spacing: 0) {
            sideMenu
                .frame(width: Layout.mainMenuSize.width)
                .frame(maxHeight: .infinity)
                // The sidebar is the navigation layer, so it carries the glass.
                .navigationGlass(Color.menuBackground(scheme), in: .rect)
            Divider().overlay(Color.outlineVariant(scheme))
            content
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Color.pasteBackground(scheme))
        }
        .frame(minWidth: Layout.mainWindowSize.width, minHeight: Layout.mainWindowSize.height)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color.appBackground(scheme))
        // Propagate the resolved scheme to SwiftUI's environment so default
        // Text ink and native controls match our custom surfaces.
        .environment(\.colorScheme, scheme)
    }

    private var sideMenu: some View {
        VStack(spacing: Spacing.tiny2X) {
            ForEach(MainWindowModel.Screen.allCases) { screen in
                Button {
                    model.select(screen)
                } label: {
                    SideMenuItem(screen: screen, isSelected: model.screen == screen, scheme: scheme)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(screen.title)
            }
            Spacer(minLength: 0)
        }
        .padding(.vertical, Spacing.small)
        .padding(.horizontal, Spacing.tiny2X)
    }

    @ViewBuilder
    private var content: some View {
        switch model.screen {
        case .pasteboard: PasteboardContentView(scheme: scheme)
        case .devices: DevicesContentView(scheme: scheme)
        case .settings: SettingsContentView(scheme: scheme)
        case .share: ShareContentView(scheme: scheme)
        case .about: AboutContentView(scheme: scheme)
        }
    }
}

private struct SideMenuItem: View {
    let screen: MainWindowModel.Screen
    let isSelected: Bool
    let scheme: ColorScheme

    var body: some View {
        HStack(spacing: Spacing.small) {
            Image(systemName: screen.icon)
                .font(.system(size: 15, weight: .regular))
                .frame(width: 20, alignment: .center)
            Text(screen.title)
                .font(AppFont.menuItem(scheme))
                .lineLimit(1)
                .minimumScaleFactor(0.85)
            Spacer(minLength: 0)
        }
        .foregroundStyle(isSelected ? Color.onPrimaryContainer(scheme) : Color.onSurface(scheme))
        .padding(.horizontal, Spacing.small)
        .padding(.vertical, Spacing.small)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(
            RoundedRectangle(cornerRadius: CornerRadius.tiny, style: .continuous)
                .fill(isSelected ? Color.selectedMenuBackground(scheme) : Color.clear)
        )
    }
}

