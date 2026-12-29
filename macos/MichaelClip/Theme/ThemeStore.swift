import SwiftUI
#if canImport(AppKit)
import AppKit
#endif

// MARK: - Theme, mirrors com.crosspaste.ui.theme.CrossPasteTheme + DesktopThemeDetector

enum ThemeMode: String, CaseIterable, Identifiable {
    case system = "system"
    case light = "light"
    case dark = "dark"
    var id: String { rawValue }
    var displayName: String {
        switch self {
        case .system: return "Follow System"
        case .light: return "Light"
        case .dark: return "Dark"
        }
    }
}

@MainActor
final class ThemeStore: ObservableObject {
    static let shared = ThemeStore()

    @Published var mode: ThemeMode {
        didSet {
            persist()
            applyAppearance()
        }
    }

    private init() {
        if let raw = UserDefaults.standard.string(forKey: "cp.themeMode"),
           let m = ThemeMode(rawValue: raw) {
            mode = m
        } else {
            mode = .system
        }
        applyAppearance()
    }

    var colorScheme: ColorScheme? {
        switch mode {
        case .system: return nil
        case .light: return .light
        case .dark: return .dark
        }
    }

    /// Keep AppKit's effective appearance in sync with the chosen theme.
    /// Without this, custom surfaces switch to dark while NSHostingView's
    /// default text and native controls (Picker, Toggle, Slider) keep drawing
    /// in light-mode ink — black text on a #0A0A0A background.
    func applyAppearance() {
        #if canImport(AppKit)
        guard let colorScheme else {
            NSApp.appearance = nil  // follow the system
            return
        }
        NSApp.appearance = NSAppearance(named: colorScheme == .dark ? .darkAqua : .aqua)
        #endif
    }

    var isDark: Bool {
        switch mode {
        case .system:
            #if canImport(AppKit)
            return NSApp.effectiveAppearance.name.rawValue.contains("Dark")
            #else
            return false
            #endif
        case .light: return false
        case .dark: return true
        }
    }

    private func persist() {
        UserDefaults.standard.set(mode.rawValue, forKey: "cp.themeMode")
    }
}

// MARK: - Semantic color accessors, resolved against the active scheme

extension Color {
    static func appBackground(_ scheme: ColorScheme) -> Color { AppColors.appBackground(scheme) }
    static func generalBackground(_ scheme: ColorScheme) -> Color { AppColors.generalBackground(scheme) }
    static func lightBorder(_ scheme: ColorScheme) -> Color { AppColors.lightBorderColor(scheme) }
    static func important(_ scheme: ColorScheme) -> Color { AppColors.importantColor(scheme) }
    static func menuBackground(_ scheme: ColorScheme) -> Color { AppColors.menuBackground(scheme) }
    static func pasteBackground(_ scheme: ColorScheme) -> Color { AppColors.pasteBackground(scheme) }
    static func pasteShimmer(_ scheme: ColorScheme) -> Color { AppColors.pasteShimmerColor(scheme) }
    static func selectedMenuBackground(_ scheme: ColorScheme) -> Color { AppColors.selectedMenuBackground(scheme) }
    static func topBackground(_ scheme: ColorScheme) -> Color { AppColors.topBackground(scheme) }
    static func searchBackground(_ scheme: ColorScheme) -> Color { AppColors.searchBackground(scheme) }

    static func onSurface(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpOnSurfaceDark : Color.cpOnSurfaceLight
    }
    static func onSurfaceVariant(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpOnSurfaceVariantDark : Color.cpOnSurfaceVariantLight
    }
    static func surfaceVariant(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceVariantDark : Color.cpSurfaceVariantLight
    }
    static func surfaceContainerLow(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceContainerLowDark : Color.cpSurfaceContainerLowLight
    }
    static func surfaceContainer(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceContainerDark : Color.cpSurfaceContainerLight
    }
    static func surfaceContainerHigh(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceContainerHighDark : Color.cpSurfaceContainerHighLight
    }
    static func surfaceContainerHighest(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceContainerHighestDark : Color.cpSurfaceContainerHighestLight
    }
    static func outline(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpOutlineDark : Color.cpOutlineLight
    }
    static func outlineVariant(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpOutlineVariantDark : Color.cpOutlineVariantLight
    }
    static func primary(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpPrimaryDark : Color.cpPrimaryLight
    }
    static func onPrimary(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpOnPrimaryDark : Color.cpOnPrimaryLight
    }
    static func primaryContainer(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpPrimaryContainerDark : Color.cpPrimaryContainerLight
    }
    static func onPrimaryContainer(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpOnPrimaryContainerDark : Color.cpOnPrimaryContainerLight
    }
    static func secondary(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSecondaryDark : Color.cpSecondaryLight
    }
    static func secondaryContainer(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSecondaryContainerDark : Color.cpSecondaryContainerLight
    }
    static func tertiary(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpTertiaryDark : Color.cpTertiaryLight
    }
    static func error(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpErrorDark : Color.cpErrorLight
    }
}

// MARK: - Semantic groups resolved against the active scheme

extension SemanticColorGroup {
    static func success(_ scheme: ColorScheme) -> SemanticColorGroup {
        scheme == .dark ? SemanticColors.darkSuccess : SemanticColors.lightSuccess
    }
    static func info(_ scheme: ColorScheme) -> SemanticColorGroup {
        scheme == .dark ? SemanticColors.darkInfo : SemanticColors.lightInfo
    }
    static func neutral(_ scheme: ColorScheme) -> SemanticColorGroup {
        scheme == .dark ? SemanticColors.darkNeutral : SemanticColors.lightNeutral
    }
    static func warning(_ scheme: ColorScheme) -> SemanticColorGroup {
        scheme == .dark ? SemanticColors.darkWarning : SemanticColors.lightWarning
    }
}

extension IconColor {
    static func amber(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkAmber : IconColors.lightAmber
    }
    static func blue(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkBlue : IconColors.lightBlue
    }
    static func cyan(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkCyan : IconColors.lightCyan
    }
    static func green(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkGreen : IconColors.lightGreen
    }
    static func indigo(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkIndigo : IconColors.lightIndigo
    }
    static func purple(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkPurple : IconColors.lightPurple
    }
    static func red(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkRed : IconColors.lightRed
    }
    static func rose(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkRose : IconColors.lightRose
    }
    static func violet(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkViolet : IconColors.lightViolet
    }
    static func yellow(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark ? IconColors.darkYellow : IconColors.lightYellow
    }
}

