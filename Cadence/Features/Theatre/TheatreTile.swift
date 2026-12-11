#if os(macOS)
import SwiftUI

/// Something on a Theatre Mode shelf.
struct TheatreItem: Identifiable {
    enum Kind {
        /// A song, played with the rest of its shelf after it.
        case track(queue: [Track], index: Int)
        case playlist(Playlist)
        /// Stands in for a shelf that failed to load.
        case retry(AppError)
    }

    let id: String
    let title: String
    let subtitle: String
    let artworkURL: URL?
    let kind: Kind

    var track: Track? {
        if case .track(let queue, let index) = kind { queue[index] } else { nil }
    }

    var symbol: String {
        switch kind {
        case .track: "music.note"
        case .playlist: "music.note.list"
        case .retry: "arrow.clockwise"
        }
    }
}

/// A big square tile on a Theatre Mode shelf. Focused, it grows, lifts on a deep shadow and
/// glows in the app color, like a console's.
struct TheatreTile: View {
    let item: TheatreItem
    let focusID: TheatreFocusID
    let side: CGFloat
    let artworkNamespace: Namespace.ID

    @Environment(TheatreModel.self) private var model
    @Environment(PlayerController.self) private var player

    private var isFocused: Bool { model.focus == focusID }
    private var isCurrent: Bool { item.track.map { $0.id == player.currentTrack?.id } ?? false }

    var body: some View {
        VStack(alignment: .leading, spacing: Theatre.tileTitleSpacing) {
            artwork
                .scaleEffect(isFocused ? Theatre.focusScale : 1, anchor: .bottom)
                .zIndex(1)
            VStack(alignment: .leading, spacing: Spacing.xxSmall) {
                Text(item.title)
                    .font(Typography.theatreTileTitle)
                Text(item.subtitle)
                    .font(Typography.theatreTileSubtitle)
                    .opacity(Opacity.secondaryOnMedia)
            }
            .lineLimit(1)
            .foregroundStyle(Palette.onPlayer)
            .frame(width: side, alignment: .leading)
        }
        .opacity(isFocused ? Opacity.opaque : Theatre.unfocusedOpacity)
        .animation(Theatre.focusSpring, value: isFocused)
        .contentShape(.rect)
        .onContinuousHover { phase in
            if case .active = phase, model.isPointing {
                model.setFocus(focusID, byKeyboard: false)
            }
        }
        .onTapGesture { model.activate(focusID) }
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isButton)
        .accessibilityAction { model.activate(focusID) }
    }

    @ViewBuilder private var artwork: some View {
        let shape = RoundedRectangle(cornerRadius: Theatre.tileCornerRadius, style: .continuous)
        ZStack(alignment: .bottomTrailing) {
            if case .retry = item.kind {
                shape.fill(.ultraThinMaterial)
                    .overlay {
                        Image(systemName: item.symbol)
                            .font(Typography.theatreTileSymbol)
                            .foregroundStyle(Palette.onPlayer)
                    }
            } else {
                ArtworkView(url: item.artworkURL, size: side, cornerRadius: Theatre.tileCornerRadius, placeholderSymbol: item.symbol)
            }
            if isCurrent {
                NowPlayingBars()
                    .padding(Spacing.small)
                    .transition(.scale.combined(with: .opacity))
            }
        }
        .frame(width: side, height: side)
        .clipShape(shape)
        .overlay {
            shape
                .strokeBorder(Palette.brand, lineWidth: Theatre.focusRingWidth)
                .opacity(isFocused ? Opacity.opaque : Opacity.hidden)
        }
        // Each tile is its own source; the stage's artwork takes the ID of the tile that
        // started the song, so it grows out of that tile and settles back into it.
        .matchedGeometryEffect(id: focusID, in: artworkNamespace)
        .shadow(color: Palette.brand.opacity(isFocused ? Theatre.glowOpacity : 0), radius: Theatre.focusGlowRadius)
        .shadow(
            color: Palette.shadow,
            radius: isFocused ? Theatre.focusShadowRadius : Elevation.shadowRadius / 2,
            y: isFocused ? Theatre.focusShadowOffsetY : Elevation.shadowOffsetY / 2
        )
        .animation(Motion.standard, value: isCurrent)
    }
}

/// A tile waiting for its shelf to load, gently pulsing.
struct TheatrePlaceholderTile: View {
    let side: CGFloat
    @State private var isDimmed = false

    var body: some View {
        VStack(alignment: .leading, spacing: Theatre.tileTitleSpacing) {
            RoundedRectangle(cornerRadius: Theatre.tileCornerRadius, style: .continuous)
                .fill(.white.opacity(Opacity.controlFill))
                .frame(width: side, height: side)
            Capsule()
                .fill(.white.opacity(Opacity.controlFill))
                .frame(width: side * Theatre.placeholderTitleFraction, height: Theatre.FontSize.tileTitle)
        }
        .opacity(isDimmed ? Opacity.unavailable : Opacity.opaque)
        .onAppear {
            withAnimation(Theatre.placeholderPulse) {
                isDimmed = true
            }
        }
        .accessibilityHidden(true)
    }
}

/// The song playing, marked by moving bars on glass.
struct NowPlayingBars: View {
    @Environment(PlayerController.self) private var player

    var body: some View {
        Image(systemName: "waveform")
            .font(Typography.theatreKeycap)
            .symbolEffect(.variableColor.iterative, isActive: player.isPlaying)
            .foregroundStyle(Palette.onPlayer)
            .frame(width: Theatre.equalizerSide, height: Theatre.equalizerSide)
            .glassEffect(.regular, in: .circle)
            .accessibilityLabel("Now Playing")
    }
}

/// A key drawn like a keyboard's, for the hints along the screen: "↩ Play", "esc Exit".
struct TheatreKeyHint: View {
    let key: String
    let label: LocalizedStringKey

    var body: some View {
        HStack(spacing: Spacing.xSmall) {
            Text(key)
                .font(Typography.theatreKeycap)
                .padding(.horizontal, Spacing.small)
                .padding(.vertical, Spacing.xxSmall)
                .background(.white.opacity(Opacity.switchSelection), in: .rect(cornerRadius: Radius.small))
                .overlay {
                    RoundedRectangle(cornerRadius: Radius.small)
                        .strokeBorder(.white.opacity(Opacity.inactive), lineWidth: 1)
                }
            Text(label)
                .font(Typography.theatreKeycap)
                .opacity(Opacity.secondaryOnMedia)
        }
        .foregroundStyle(Palette.onPlayer)
    }
}

/// A big round control on the stage. Focused, it grows and glows; switched on (Shuffle,
/// Repeat, Lyrics), it fills with the app color.
struct TheatreControlButton: View {
    let control: StageControl
    let symbol: String
    let label: LocalizedStringKey
    var isPrimary = false
    var isOn = false
    var isEnabled = true

    @Environment(TheatreModel.self) private var model

    private var isFocused: Bool { model.focus == .control(control) }
    private var side: CGFloat { isPrimary ? Theatre.stagePrimaryControlSide : Theatre.stageControlSide }

    var body: some View {
        Image(systemName: symbol)
            .font(isPrimary ? Typography.theatrePrimaryControl : Typography.theatreControl)
            .contentTransition(.symbolEffect(.replace))
            .foregroundStyle(isOn ? Palette.onBrand : Palette.onPlayer)
            .frame(width: side, height: side)
            .background {
                Circle()
                    .fill(Palette.brand)
                    .opacity(isOn ? Opacity.opaque : Opacity.hidden)
            }
            .glassEffect(.regular.interactive(), in: .circle)
            .overlay {
                Circle()
                    .strokeBorder(Palette.brand, lineWidth: Theatre.focusRingWidth)
                    .opacity(isFocused ? Opacity.opaque : Opacity.hidden)
            }
            .shadow(color: Palette.brand.opacity(isFocused ? Theatre.glowOpacity : 0), radius: Theatre.focusGlowRadius)
            .scaleEffect(isFocused ? Theatre.focusedControlScale : 1)
            .opacity(isEnabled ? Opacity.opaque : Opacity.inactive)
            .animation(Theatre.focusSpring, value: isFocused)
            .animation(Motion.standard, value: isOn)
            .contentShape(.circle)
            .onContinuousHover { phase in
                if case .active = phase, model.isPointing {
                    model.setFocus(.control(control), byKeyboard: false)
                }
            }
            .onTapGesture {
                guard isEnabled else { return }
                model.activate(.control(control))
            }
            .accessibilityElement()
            .accessibilityLabel(label)
            .accessibilityAddTraits(.isButton)
            .accessibilityAction { if isEnabled { model.activate(.control(control)) } }
    }
}
#endif
