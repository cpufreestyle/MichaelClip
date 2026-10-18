import SwiftUI

// MARK: - Design Tokens extracted from CrossPaste 2.2.0 (app-desktop-2.2.0.jar)
// Source: com.crosspaste.ui.theme.CrossPasteColor (Kotlin/Compose Multiplatform)
// Color values are ARGB longs decoded from the bytecode static initializer.

extension Color {
    // MARK: Light scheme (CrossPasteColor.lightColorScheme)
    static let cpPrimaryLight = Color(hex: "#3B82F6")
    static let cpOnPrimaryLight = Color(hex: "#FFFFFF")
    static let cpPrimaryContainerLight = Color(hex: "#DBEAFE")
    static let cpOnPrimaryContainerLight = Color(hex: "#1E3A8A")
    static let cpSecondaryLight = Color(hex: "#6366F1")
    static let cpOnSecondaryLight = Color(hex: "#FFFFFF")
    static let cpSecondaryContainerLight = Color(hex: "#E0E7FF")
    static let cpOnSecondaryContainerLight = Color(hex: "#312E81")
    static let cpTertiaryLight = Color(hex: "#EC4899")
    static let cpOnTertiaryLight = Color(hex: "#FFFFFF")
    static let cpTertiaryContainerLight = Color(hex: "#FCE7F3")
    static let cpOnTertiaryContainerLight = Color(hex: "#831843")
    static let cpErrorLight = Color(hex: "#EF4444")
    static let cpOnErrorLight = Color(hex: "#FFFFFF")
    static let cpErrorContainerLight = Color(hex: "#FEE2E2")
    static let cpOnErrorContainerLight = Color(hex: "#7F1D1D")
    static let cpBackgroundLight = Color(hex: "#FFFFFF")
    static let cpOnBackgroundLight = Color(hex: "#1A1A1A")
    static let cpSurfaceLight = Color(hex: "#FFFFFF")
    static let cpOnSurfaceLight = Color(hex: "#1A1A1A")
    static let cpSurfaceVariantLight = Color(hex: "#F3F4F6")
    static let cpOnSurfaceVariantLight = Color(hex: "#6B7280")
    static let cpOutlineLight = Color(hex: "#9CA3AF")
    static let cpOutlineVariantLight = Color(hex: "#E5E7EB")
    static let cpScrimLight = Color(hex: "#000000")
    static let cpInverseSurfaceLight = Color(hex: "#1F2937")
    static let cpInverseOnSurfaceLight = Color(hex: "#F3F4F6")
    static let cpInversePrimaryLight = Color(hex: "#93C5FD")
    static let cpSurfaceDimLight = Color(hex: "#E5E7EB")
    static let cpSurfaceBrightLight = Color(hex: "#FFFFFF")
    static let cpSurfaceContainerLowestLight = Color(hex: "#FFFFFF")
    static let cpSurfaceContainerLowLight = Color(hex: "#FAFAFA")
    static let cpSurfaceContainerLight = Color(hex: "#F6F7F8")
    static let cpSurfaceContainerHighLight = Color(hex: "#F1F3F5")
    static let cpSurfaceContainerHighestLight = Color(hex: "#E5E7EB")

    // MARK: Dark scheme (CrossPasteColor.darkColorScheme)
    static let cpPrimaryDark = Color(hex: "#60A5FA")
    static let cpOnPrimaryDark = Color(hex: "#1E3A5F")
    static let cpPrimaryContainerDark = Color(hex: "#1E3A8A")
    static let cpOnPrimaryContainerDark = Color(hex: "#DBEAFE")
    static let cpSecondaryDark = Color(hex: "#818CF8")
    static let cpOnSecondaryDark = Color(hex: "#1E1B4B")
    static let cpSecondaryContainerDark = Color(hex: "#312E81")
    static let cpOnSecondaryContainerDark = Color(hex: "#E0E7FF")
    static let cpTertiaryDark = Color(hex: "#F472B6")
    static let cpOnTertiaryDark = Color(hex: "#500724")
    static let cpTertiaryContainerDark = Color(hex: "#831843")
    static let cpOnTertiaryContainerDark = Color(hex: "#FCE7F3")
    static let cpErrorDark = Color(hex: "#F87171")
    static let cpOnErrorDark = Color(hex: "#450A0A")
    static let cpErrorContainerDark = Color(hex: "#7F1D1D")
    static let cpOnErrorContainerDark = Color(hex: "#FEE2E2")
    static let cpBackgroundDark = Color(hex: "#0A0A0A")
    static let cpOnBackgroundDark = Color(hex: "#FAFAFA")
    static let cpSurfaceDark = Color(hex: "#0A0A0A")
    static let cpOnSurfaceDark = Color(hex: "#FAFAFA")
    static let cpSurfaceVariantDark = Color(hex: "#374151")
    static let cpOnSurfaceVariantDark = Color(hex: "#9CA3AF")
    static let cpOutlineDark = Color(hex: "#6B7280")
    static let cpOutlineVariantDark = Color(hex: "#374151")
    static let cpScrimDark = Color(hex: "#000000")
    static let cpInverseSurfaceDark = Color(hex: "#F3F4F6")
    static let cpInverseOnSurfaceDark = Color(hex: "#1F2937")
    static let cpInversePrimaryDark = Color(hex: "#3B82F6")
    static let cpSurfaceDimDark = Color(hex: "#0A0A0A")
    static let cpSurfaceBrightDark = Color(hex: "#374151")
    static let cpSurfaceContainerLowestDark = Color(hex: "#050505")
    static let cpSurfaceContainerLowDark = Color(hex: "#111111")
    static let cpSurfaceContainerDark = Color(hex: "#171717")
    static let cpSurfaceContainerHighDark = Color(hex: "#1F1F1F")
    static let cpSurfaceContainerHighestDark = Color(hex: "#2A2A2A")
}

// MARK: - Hex initializer

extension Color {
    init(hex: String) {
        let h = hex.trimmingCharacters(in: CharacterSet.alphanumerics.inverted)
        var int: UInt64 = 0
        Scanner(string: h).scanHexInt64(&int)
        let r, g, b: Double
        switch h.count {
        case 6:
            r = Double((int >> 16) & 0xFF) / 255
            g = Double((int >> 8) & 0xFF) / 255
            b = Double(int & 0xFF) / 255
        default:
            r = 1; g = 1; b = 1
        }
        self.init(red: r, green: g, blue: b)
    }
}

