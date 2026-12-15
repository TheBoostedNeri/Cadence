import SwiftUI
#if os(iOS)
import UIKit
#else
import AppKit
#endif

/// Semantic colors. Every token resolves separately for light and dark appearance.
enum Palette {
    /// Brand color: the one chosen in Settings, purple (Assets.xcassets/AccentColor) by default.
    /// Views that read it redraw when the choice changes.
    static var brand: Color { AppearanceSettings.shared.accent.color }
    /// Text and icons drawn on brand-colored surfaces, such as prominent buttons.
    static let onBrand = Color.white
    static let textPrimary = Color.primary
    static let textSecondary = Color.secondary
    static let backgroundTop = Color(light: 0xF3F0FF, dark: 0x17132B)
    #if os(iOS)
    static let backgroundBottom = Color(uiColor: .systemBackground)
    static let surface = Color(uiColor: .systemBackground)
    static let artworkPlaceholder = Color(uiColor: .tertiarySystemFill)
    /// Raised cards on a page, like an artist's latest release.
    static let cardFill = Color(uiColor: .tertiarySystemFill)
    /// Controls with nothing to act on, like the mini player's buttons with nothing playing.
    static let textDisabled = Color(uiColor: .tertiaryLabel)
    #else
    static let backgroundBottom = Color(nsColor: .windowBackgroundColor)
    static let surface = Color(nsColor: .windowBackgroundColor)
    static let artworkPlaceholder = Color(nsColor: .tertiarySystemFill)
    static let cardFill = Color(nsColor: .tertiarySystemFill)
    static let textDisabled = Color(nsColor: .tertiaryLabelColor)
    #endif
    static let playerBackground = Color.black
    static let onPlayer = Color.white
    /// Theatre Mode keeps to white rather than the app color: focus rings and glows, eyebrows,
    /// controls that are on and prominent buttons.
    static let theatreAccent = Color.white
    /// Type and symbols on Theatre Mode's accent.
    static let onTheatreAccent = Color.black
    /// Theatre Mode's tiles drawn without artwork, like genres and New Playlist.
    static let theatreTileFill = Color.white.opacity(Opacity.switchSelection)
    static let scrim = Color.black.opacity(Opacity.scrim)
    static let backdropDim = Color.black.opacity(Opacity.backdropDim)
    /// Behind Now Playing's selected buttons and pressed controls.
    static let controlFill = Color.primary.opacity(Opacity.controlFill)
    static let shadow = Color.black.opacity(Opacity.shadow)
    static let inactive = Color.secondary.opacity(Opacity.inactive)
    static let success = Color.green
    static let warning = Color.orange
    static let destructive = Color.red
    /// Discover's genre tiles take these in turn, like Apple Music's colorful Browse tiles.
    static let genreTints: [Color] = [.pink, .orange, .purple, .blue, .teal, .red, .indigo, .green, .mint, .cyan, .brown]

    static let backgroundGradient = LinearGradient(
        colors: [backgroundTop, backgroundBottom],
        startPoint: .top,
        endPoint: .center
    )
}

/// The app's main color, chosen in Settings. Each adapts to light and dark appearance.
enum AppAccent: String, CaseIterable, Identifiable {
    case purple
    case indigo
    case blue
    case teal
    case green
    case orange
    case red
    case pink

    var id: Self { self }

    var color: Color {
        switch self {
        // The asset by name: `.accentColor` follows the app's tint, which is this choice
        // itself, so it would show whichever color is picked rather than purple.
        case .purple: Color("AccentColor")
        case .indigo: .indigo
        case .blue: .blue
        case .teal: .teal
        case .green: .green
        case .orange: .orange
        case .red: .red
        case .pink: .pink
        }
    }

    /// The home screen icon in this color: one of the alternate icons in Resources, or nil for
    /// the main purple icon.
    var iconName: String? {
        switch self {
        case .purple: nil
        default: "AppIcon-\(rawValue.prefix(1).uppercased())\(rawValue.dropFirst())"
        }
    }

    var name: LocalizedStringResource {
        switch self {
        case .purple: "Purple"
        case .indigo: "Indigo"
        case .blue: "Blue"
        case .teal: "Teal"
        case .green: "Green"
        case .orange: "Orange"
        case .red: "Red"
        case .pink: "Pink"
        }
    }
}

/// The chosen app color, shared by the whole app and kept across launches. Shared rather than
/// in the environment so `Palette.brand` stays one call everywhere, including outside views.
@Observable
final class AppearanceSettings {
    static let shared = AppearanceSettings()

    var accent: AppAccent {
        didSet { UserDefaults.standard.set(accent.rawValue, forKey: StorageKey.appAccent) }
    }

    private init() {
        accent = UserDefaults.standard.string(forKey: StorageKey.appAccent).flatMap(AppAccent.init(rawValue:)) ?? .purple
    }

    /// Picks a new app color and, on iPhone and iPad, the home screen icon to match. iOS
    /// confirms an icon change with its own alert, so this only runs when the person picks.
    func choose(_ accent: AppAccent) {
        self.accent = accent
        #if os(iOS)
        let application = UIApplication.shared
        guard application.supportsAlternateIcons, application.alternateIconName != accent.iconName else { return }
        Task {
            // A failed switch leaves the old icon; the app color has still changed, so
            // there's nothing worth interrupting for.
            try? await application.setAlternateIconName(accent.iconName)
        }
        #endif
    }
}

extension Color {
    /// A color that switches between two sRGB hex values based on the current appearance.
    init(light: UInt32, dark: UInt32) {
        #if os(iOS)
        self.init(uiColor: UIColor { traits in
            UIColor(hex: traits.userInterfaceStyle == .dark ? dark : light)
        })
        #else
        self.init(nsColor: NSColor(name: nil) { appearance in
            NSColor(hex: appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? dark : light)
        })
        #endif
    }
}

#if os(iOS)
private typealias PlatformColor = UIColor
#else
private typealias PlatformColor = NSColor
#endif

private extension PlatformColor {
    convenience init(hex: UInt32) {
        let channelMax: CGFloat = 255
        self.init(
            red: CGFloat((hex >> 16) & 0xFF) / channelMax,
            green: CGFloat((hex >> 8) & 0xFF) / channelMax,
            blue: CGFloat(hex & 0xFF) / channelMax,
            alpha: 1
        )
    }
}
