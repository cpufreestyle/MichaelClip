import SwiftUI

// MARK: - Spacing scale (AppUISize.kt)
// zero .5 / tiny5X 1 / tiny4X 2 / tiny3X 4 / tiny2X 6 / tiny 8 /
// small3X 10 / small2X 12 / small 14 / medium 16 / large 18 /
// large2X 20 / xLarge 24 / xxLarge 32 / xxxLarge 36 / xxxxLarge 48 /
// huge 60 / enormous 64 / giant 72 / titanic 80 / massive 96 /
// colossal 120 / gigantic 144

enum Spacing {
    static let zero: CGFloat = 0
    static let tiny6X: CGFloat = 0.5
    static let tiny5X: CGFloat = 1
    static let tiny4X: CGFloat = 2
    static let tiny3X: CGFloat = 4
    static let tiny2X: CGFloat = 6
    static let tiny: CGFloat = 8
    static let small3X: CGFloat = 10
    static let small2X: CGFloat = 12
    static let small: CGFloat = 14
    static let medium: CGFloat = 16
    static let large: CGFloat = 18
    static let large2X: CGFloat = 20
    static let xLarge: CGFloat = 24
    static let xxLarge: CGFloat = 32
    static let xxxLarge: CGFloat = 36
    static let xxxxLarge: CGFloat = 48
    static let huge: CGFloat = 60
    static let enormous: CGFloat = 64
    static let giant: CGFloat = 72
    static let titanic: CGFloat = 80
    static let massive: CGFloat = 96
    static let colossal: CGFloat = 120
    static let gigantic: CGFloat = 144
}

// MARK: - Corner radii derived from the same scale

enum CornerRadius {
    static let zero: CGFloat = 0
    static let tiny4X: CGFloat = 2
    static let tiny3X: CGFloat = 4
    static let tiny2X: CGFloat = 6
    static let tiny: CGFloat = 8
    static let small3X: CGFloat = 10
    static let small2X: CGFloat = 12
    static let small: CGFloat = 14
    static let medium: CGFloat = 16
    static let xLarge: CGFloat = 24
    static let xxLarge: CGFloat = 32
}

// MARK: - Window layout (DesktopAppSize.createAppSizeValue)
// Recovered from the bytecode's DpSize creation order and the constructor's
// parameter slots:
//   slot 7  = DpSize(160, 700)          -> deviceHeight/dialogWidth inputs
//   slot 9  = DpSize(440, 700)          -> side paste content
//   slot 11 = DpSize(700, 160+440=600)  -> mainWindowSize  (700 x 600)
//   slot 15 = DpSize(408, 100)          -> mainPasteSize    (408 x 100)
//   slot 20 = DpSize(480, 360)          -> sidePasteContentSize
//   slot 25 = DpSize(360-12, 360-12)    -> sidePasteSize
//   slot 28 = DpSize(480-12, 360-24)    -> bubbleBodySize

enum Layout {
    static let mainWindowSize = CGSize(width: 700, height: 600)
    static let mainPasteSize = CGSize(width: 408, height: 100)
    static let deviceHeight: CGFloat = 40
    static let dialogWidth: CGFloat = 280
    static let settingsItemHeight: CGFloat = 400
    static let notificationViewMinWidth: CGFloat = 320
    static let notificationViewMaxWidth: CGFloat = 160
    static let tokenViewWidth: CGFloat = 700
    static let mainMenuSize = CGSize(width: 160, height: 700)
    static let mainContentSize = CGSize(width: 440, height: 700)
    static let windowDecorationHeight: CGFloat = 64
    static let sidePasteContentSize = CGSize(width: 480, height: 360)
    static let sidePasteSize = CGSize(width: 348, height: 348)
    static let sideSearchTopBarHeight: CGFloat = 64
    static let sideSearchPaddingSize: CGFloat = 16
    static let sideSearchWindowHeight: CGFloat = 332
    static let sideTitleHeight: CGFloat = 12
    static let bubbleBodySize = CGSize(width: 468, height: 336)
    static let bubbleCornerRadius: CGFloat = 24
    static let bubbleTailWidth: CGFloat = 12
    static let bubbleTailHeight: CGFloat = 12

    static let minSearchWindowHeight = 250
    static let maxSearchWindowHeight = 420
    static let screenClampMargin: CGFloat = 8
    static let minPlausibleUsableSize: CGFloat = 40
}

// MARK: - Typography (AppUIFont / DesktopAppUIFont)

enum AppFont {
    static func mediumBody(_ scheme: ColorScheme) -> Font {
        .system(size: 14, weight: .regular)
    }
    static func generalBody(_ scheme: ColorScheme) -> Font {
        .system(size: 14, weight: .regular)
    }
    static func pasteText(_ scheme: ColorScheme) -> Font {
        .system(size: 16, weight: .regular)
    }
    static func detailPasteText(_ scheme: ColorScheme) -> Font {
        .system(size: 16, weight: .regular)
    }
    static func menuItem(_ scheme: ColorScheme) -> Font {
        .system(size: 14, weight: .light)
    }
    static func settingsItemTitle(_ scheme: ColorScheme) -> Font {
        .system(size: 14, weight: .medium)
    }
    static func bottomSolidTitle(_ scheme: ColorScheme) -> Font {
        .system(size: 14, weight: .bold)
    }
    static func tips(_ scheme: ColorScheme) -> Font {
        .system(size: 14, weight: .bold)
    }
    static func emptyScreenTips(_ scheme: ColorScheme) -> Font {
        .system(size: 22, weight: .regular)
    }
    static func propertyText(_ scheme: ColorScheme) -> Font {
        .system(size: 12, weight: .medium)
    }
    static func numberText(_ scheme: ColorScheme) -> Font {
        .system(size: 14, weight: .bold, design: .monospaced)
    }
    static func keyboardChar(_ scheme: ColorScheme) -> Font {
        .system(size: 12, weight: .medium)
    }
    static func sidePasteTitle(_ scheme: ColorScheme) -> Font {
        .system(size: 16, weight: .medium)
    }
    static func sidePasteTime(_ scheme: ColorScheme) -> Font {
        .system(size: 12, weight: .light)
    }
    static func tooltip(_ scheme: ColorScheme) -> Font {
        .system(size: 12, weight: .regular)
    }
    static func storePath(_ selected: Bool) -> Font {
        .system(size: selected ? 14 : 12, weight: .bold, design: .monospaced)
    }
}
