import SwiftUI

// MARK: - Semantic colors (ThemeExt.SemanticColorGroup)
// Source: com.crosspaste.ui.theme.SemanticColorGroup + IconColor, decoded from bytecode.
// Each group has color / onColor / container / onContainer / surface.

struct SemanticColorGroup {
    let color: Color
    let onColor: Color
    let container: Color
    let onContainer: Color
    let surface: Color
}

enum SemanticColors {
    static let lightSuccess = SemanticColorGroup(
        color: Color(hex: "15803D"), onColor: Color(hex: "FFFFFF"),
        container: Color(hex: "F0FDF4"), onContainer: Color(hex: "052E16"),
        surface: Color(hex: "DCFCE7"))
    static let darkSuccess = SemanticColorGroup(
        color: Color(hex: "22C55E"), onColor: Color(hex: "052E16"),
        container: Color(hex: "F0FDF4"), onContainer: Color(hex: "052E16"),
        surface: Color(hex: "0A2818"))

    static let lightInfo = SemanticColorGroup(
        color: Color(hex: "3B82F6"), onColor: Color(hex: "FFFFFF"),
        container: Color(hex: "DBEAFE"), onContainer: Color(hex: "1E3A8A"),
        surface: Color(hex: "EFF6FF"))
    static let darkInfo = SemanticColorGroup(
        color: Color(hex: "60A5FA"), onColor: Color(hex: "1E3A5F"),
        container: Color(hex: "1E3A8A"), onContainer: Color(hex: "DBEAFE"),
        surface: Color(hex: "111C2E"))

    static let lightNeutral = SemanticColorGroup(
        color: Color(hex: "6B7280"), onColor: Color(hex: "FFFFFF"),
        container: Color(hex: "F3F4F6"), onContainer: Color(hex: "1F2937"),
        surface: Color(hex: "F9FAFB"))
    static let darkNeutral = SemanticColorGroup(
        color: Color(hex: "9CA3AF"), onColor: Color(hex: "1F2937"),
        container: Color(hex: "374151"), onContainer: Color(hex: "F3F4F6"),
        surface: Color(hex: "151C26"))

    static let lightWarning = SemanticColorGroup(
        color: Color(hex: "F59E0B"), onColor: Color(hex: "FFFFFF"),
        container: Color(hex: "FEF3C7"), onContainer: Color(hex: "78350F"),
        surface: Color(hex: "FFFBEB"))
    static let darkWarning = SemanticColorGroup(
        color: Color(hex: "FBBF24"), onColor: Color(hex: "78350F"),
        container: Color(hex: "78350F"), onContainer: Color(hex: "FEF3C7"),
        surface: Color(hex: "2A1E08"))
}

// MARK: - Icon colors (IconColor Companion LIGHT_*/DARK_*)

struct IconColor {
    let bgColor: Color
    let color: Color
}

enum IconColors {
    static let lightAmber = IconColor(bgColor: Color(hex: "FEF3C7"), color: Color(hex: "D97706"))
    static let darkAmber = IconColor(bgColor: Color(hex: "78350F"), color: Color(hex: "FBBF24"))
    static let lightBlue = IconColor(bgColor: Color(hex: "DBEAFE"), color: Color(hex: "3B82F6"))
    static let darkBlue = IconColor(bgColor: Color(hex: "93C5FD"), color: Color(hex: "3B82F6"))
    static let lightCyan = IconColor(bgColor: Color(hex: "CFFAFE"), color: Color(hex: "06B6D4"))
    static let darkCyan = IconColor(bgColor: Color(hex: "164E63"), color: Color(hex: "22D3EE"))
    static let lightGreen = IconColor(bgColor: Color(hex: "DCFCE7"), color: Color(hex: "16A34A"))
    static let darkGreen = IconColor(bgColor: Color(hex: "15803D"), color: Color(hex: "4ADE80"))
    static let lightIndigo = IconColor(bgColor: Color(hex: "E0E7FF"), color: Color(hex: "6366F1"))
    static let darkIndigo = IconColor(bgColor: Color(hex: "312E81"), color: Color(hex: "818CF8"))
    static let lightPurple = IconColor(bgColor: Color(hex: "F3E8FF"), color: Color(hex: "9333EA"))
    static let darkPurple = IconColor(bgColor: Color(hex: "4C1D95"), color: Color(hex: "C084FC"))
    static let lightRed = IconColor(bgColor: Color(hex: "FEE2E2"), color: Color(hex: "EF4444"))
    static let darkRed = IconColor(bgColor: Color(hex: "FCA5A5"), color: Color(hex: "7F1D1D"))
    static let lightRose = IconColor(bgColor: Color(hex: "FFE4E6"), color: Color(hex: "F43F5E"))
    static let darkRose = IconColor(bgColor: Color(hex: "BE123C"), color: Color(hex: "FB7185"))
    static let lightViolet = IconColor(bgColor: Color(hex: "EDE9FE"), color: Color(hex: "8B5CF6"))
    static let darkViolet = IconColor(bgColor: Color(hex: "4C1D95"), color: Color(hex: "C084FC"))
    static let lightYellow = IconColor(bgColor: Color(hex: "FEF9C3"), color: Color(hex: "EAB308"))
    static let darkYellow = IconColor(bgColor: Color(hex: "854D0E"), color: Color(hex: "FDE047"))
}

// MARK: - AppUIColors semantic accessors (AppUIColors.kt)

enum AppColors {
    static func appBackground(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceDark : Color.cpSurfaceLight
    }
    static func generalBackground(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceContainerHighestDark : Color.cpSurfaceContainerHighestLight
    }
    static func lightBorderColor(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpOutlineDark : Color.cpOutlineLight
    }
    static func importantColor(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpPrimaryDark : Color.cpPrimaryLight
    }
    static func menuBackground(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceBrightDark : Color.cpSurfaceBrightLight
    }
    static func pasteBackground(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpBackgroundDark : Color.cpBackgroundLight
    }
    static func pasteShimmerColor(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSecondaryContainerDark : Color.cpSecondaryContainerLight
    }
    static func selectedMenuBackground(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpPrimaryContainerDark : Color.cpPrimaryContainerLight
    }
    static func topBackground(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceContainerLowestDark : Color.cpSurfaceContainerLowestLight
    }
    static func searchBackground(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.cpSurfaceDark : Color.cpSurfaceLight
    }
}

extension IconColor {
    static func neutral(_ scheme: ColorScheme) -> IconColor {
        scheme == .dark
            ? IconColor(bgColor: Color.cpSurfaceContainerHighestDark, color: Color.cpOnSurfaceVariantDark)
            : IconColor(bgColor: Color.cpSurfaceContainerHighestLight, color: Color.cpOnSurfaceVariantLight)
    }
}
// MARK: - Liquid Glass (macOS 26 / iOS 26)

/// Glass belongs to the navigation layer only — the sidebar, the floating
/// search panel and window chrome. Content surfaces (the pasteboard list,
/// settings forms, any text block) stay opaque, because translucency there
/// costs the contrast those layers were tuned for.
enum GlassSurface {
    /// True when the OS can render real Liquid Glass.
    static var isSupported: Bool {
        if #available(macOS 26.0, iOS 26.0, *) { return true }
        return false
    }
}

extension View {
    /// Navigation-layer material. Renders Liquid Glass on 26+, and the
    /// supplied solid colour everywhere else, so older systems keep the
    /// look they were designed against.
    @ViewBuilder
    func navigationGlass<S: Shape>(_ fallback: Color, in shape: S) -> some View {
        if #available(macOS 26.0, iOS 26.0, watchOS 26.0, *) {
            self.glassEffect(.regular, in: shape)
        } else {
            self.background(fallback, in: shape)
        }
    }


}
