#if os(macOS)
import SwiftUI

// MARK: - Models

/// A key and what it does, shown along the bottom of the hero: "↩ Play", "⌥↩ More".
struct TheatreHint: Identifiable {
    let key: String
    let label: LocalizedStringKey
    var id: String { key }

    static let play = TheatreHint(key: "↩", label: "Play")
    static let open = TheatreHint(key: "↩", label: "Open")
    static let shuffle = TheatreHint(key: "⇧↩", label: "Shuffle")
    static let more = TheatreHint(key: "⌥↩", label: "More")
}

/// Something on a Theatre Mode shelf or grid: a song, a playlist, an album, a genre, or a way
/// to see more.
struct TheatreItem: Identifiable {
    let id: String
    let title: String
    let subtitle: String
    var artworkURL: URL?
    var symbol = "music.note"
    /// Genre tiles are a color with a symbol, rather than artwork.
    var tint: Color?
    /// A chart's rank.
    var badge: String?
    /// The song, which the tile marks while it plays.
    var track: Track?
    var hints: [TheatreHint] = [.play, .more]
    var menu: TheatreMenuSource?
    let perform: (TheatreActivation.Kind) -> Void
}

/// A titled row of tiles.
struct TheatreShelf: Identifiable {
    enum Content {
        case loading
        case items([TheatreItem])
    }

    let id: String
    let title: LocalizedStringKey
    var subtitle: String?
    let content: Content

    var items: [TheatreItem] {
        if case .items(let items) = content { items } else { [] }
    }

    var focusRow: TheatreFocusRow? {
        items.isEmpty ? nil : TheatreFocusRow(id: id, items: items.indices.map { .item(row: id, index: $0) })
    }

    /// A shelf of `state`'s items, a placeholder while it loads, and a single Try Again tile
    /// if it fails. Empty shelves have nothing to show and are dropped by the page.
    static func from<Value>(
        _ state: LoadState<[Value]>,
        id: String,
        title: LocalizedStringKey,
        subtitle: String? = nil,
        retry: @escaping () async -> Void,
        item: ([Value], Int) -> TheatreItem
    ) -> TheatreShelf {
        switch state {
        case .idle, .loading:
            return TheatreShelf(id: id, title: title, subtitle: subtitle, content: .loading)
        case .failed(let error):
            return TheatreShelf(id: id, title: title, subtitle: subtitle, content: .items([.retry(id: "\(id).retry", error: error, retry: retry)]))
        case .loaded(let values):
            let shown = Array(values.prefix(Theatre.shelfLimit))
            return TheatreShelf(id: id, title: title, subtitle: subtitle, content: .items(shown.indices.map { item(shown, $0) }))
        }
    }
}

extension TheatreItem {
    /// A song on a shelf, playing the shelf from it.
    static func track(
        _ tracks: [Track],
        at index: Int,
        id: String,
        player: PlayerController,
        badge: String? = nil
    ) -> TheatreItem {
        let track = tracks[index]
        return TheatreItem(
            id: "\(id).\(index).\(track.id)",
            title: track.title,
            subtitle: track.artist,
            artworkURL: track.largeArtworkURL ?? track.artworkURL,
            badge: badge,
            track: track,
            hints: [.play, .shuffle, .more],
            menu: .track(track)
        ) { kind in
            if kind == .alternate {
                player.play(tracks.shuffled())
            } else {
                player.play(tracks, startingAt: index)
            }
        }
    }

    /// Stands in for a shelf that failed to load.
    static func retry(id: String, error: AppError, retry: @escaping () async -> Void) -> TheatreItem {
        TheatreItem(
            id: id,
            title: error.title,
            subtitle: String(localized: "Try Again"),
            symbol: "arrow.clockwise",
            tint: .white.opacity(Opacity.controlFill),
            hints: [TheatreHint(key: "↩", label: "Try Again")]
        ) { _ in
            Task { await retry() }
        }
    }

    /// The last tile of a shelf that shows only part of what there is.
    static func seeAll(id: String, subtitle: String, perform: @escaping () -> Void) -> TheatreItem {
        TheatreItem(
            id: id,
            title: String(localized: "See All"),
            subtitle: subtitle,
            symbol: "arrow.right",
            tint: .white.opacity(Opacity.controlFill),
            hints: [.open]
        ) { _ in perform() }
    }
}

/// A big labelled button, like a page's Play and Shuffle.
struct TheatreButton: Identifiable {
    let id: String
    let title: LocalizedStringKey
    let systemImage: String
    var isProminent = false
    var isEnabled = true
    var menu: TheatreMenuSource?
    let perform: (TheatreActivation.Kind) -> Void
}

/// A song in a Theatre Mode list.
struct TheatreSong: Identifiable {
    enum Leading {
        case artwork
        case number(Int)
        case rank(Int)
    }

    let id: String
    let track: Track
    var leading = Leading.artwork
    /// Shown at the end of the row: its length, or when it was played or added.
    var detail: String?
    var showsArtist = true
    var menu: TheatreMenuSource?
    let play: (TheatreActivation.Kind) -> Void
}

// MARK: - Tiles

/// A big square tile. Focused, it grows and lifts on a deep shadow, framed by the glass lens
/// flowing over from the tile focused before it.
struct TheatreTile: View {
    let item: TheatreItem
    let focusID: TheatreFocusID
    let side: CGFloat

    @Environment(TheatreModel.self) private var model
    @Environment(PlayerController.self) private var player

    private var isFocused: Bool { model.shows(focusID) }

    private var isCurrent: Bool {
        guard let track = item.track, let current = player.currentTrack else { return false }
        return track.id == current.id || CatalogPlayback.isCurrent(track, in: player)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: Theatre.tileTitleSpacing) {
            artwork
                // Inside the scale, so the lens frames the artwork as it grows.
                .theatreLens(focusID, shape: .tile)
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
        .theatreEdgeBlur()
        .theatreFocusable(focusID, menu: item.menu, lens: nil, perform: item.perform)
        .accessibilityElement(children: .combine)
    }

    @ViewBuilder private var artwork: some View {
        let shape = RoundedRectangle(cornerRadius: Theatre.tileCornerRadius, style: .continuous)
        ZStack(alignment: .bottomTrailing) {
            if let tint = item.tint {
                shape.fill(tint.gradient)
                    .overlay {
                        Image(systemName: item.symbol)
                            .font(Typography.theatreTileSymbol)
                            .foregroundStyle(Palette.onPlayer)
                    }
            } else {
                ArtworkView(url: item.artworkURL, size: side, cornerRadius: Theatre.tileCornerRadius, placeholderSymbol: item.symbol)
            }
            if let badge = item.badge {
                Text(badge)
                    .font(Typography.theatreShelfTitle)
                    .foregroundStyle(Palette.onPlayer)
                    .padding(.horizontal, Spacing.medium)
                    .padding(.vertical, Spacing.xSmall)
                    .glassEffect(.regular, in: .capsule)
                    .padding(Spacing.small)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            }
            if isCurrent {
                NowPlayingBars()
                    .padding(Spacing.small)
                    .transition(.scale.combined(with: .opacity))
            }
        }
        .frame(width: side, height: side)
        .clipShape(shape)
        // Cast by the tile's shape behind the artwork rather than by the artwork itself: a
        // shape's shadow draws without rendering the artwork offscreen and blurring it, which
        // every tile would otherwise redo each frame as tiles spring about while scrolling.
        .background {
            shape
                .fill(.black)
                .shadow(
                    color: Palette.shadow,
                    radius: isFocused ? Theatre.focusShadowRadius : Elevation.shadowRadius / 2,
                    y: isFocused ? Theatre.focusShadowOffsetY : Elevation.shadowOffsetY / 2
                )
        }
        .animation(Motion.standard, value: isCurrent)
    }
}

/// A tile waiting for its shelf to load, gently pulsing.
struct TheatrePlaceholderTile: View {
    let side: CGFloat
    @State private var isDimmed = false
    @Environment(\.theatreFeatherArrival) private var arrival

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
        .theatreEdgeBlur()
        .onAppear {
            arrival?.beginLoading()
            withAnimation(Theatre.placeholderPulse) {
                isDimmed = true
            }
        }
        // Its shelf's tiles in, they arrive in their turn, as they would have with the page.
        .onDisappear { arrival?.endLoading() }
        .accessibilityHidden(true)
    }
}

/// One shelf: its title, then its tiles in a row that slides to keep the focus in view.
struct TheatreShelfRow: View {
    let shelf: TheatreShelf
    let tileSide: CGFloat

    @Environment(TheatreModel.self) private var model

    /// Read only for the title's emphasis, which changes as the focus comes and goes, not as
    /// it moves along the shelf.
    private var hasFocus: Bool { model.rowFocus(shelf.id).isFocused }

    var body: some View {
        VStack(alignment: .leading, spacing: Theatre.shelfTitleSpacing - Theatre.shelfFocusRoom) {
            HStack(alignment: .firstTextBaseline, spacing: Spacing.medium) {
                Text(shelf.title)
                    .font(Typography.theatreShelfTitle)
                if let subtitle = shelf.subtitle {
                    Text(subtitle)
                        .font(Typography.theatreTileSubtitle)
                        .opacity(Opacity.secondaryOnMedia)
                        .lineLimit(1)
                }
            }
            .foregroundStyle(Palette.onPlayer)
            .opacity(hasFocus ? Opacity.opaque : Opacity.secondaryOnMedia)
            .padding(.horizontal, Theatre.edgeMargin)
            .animation(Theatre.focusSpring, value: hasFocus)
            .theatreFeather()
            .theatreEdgeBlur()
            .theatreTrail()
            .accessibilityAddTraits(.isHeader)
            ScrollViewReader { proxy in
                ScrollView(.horizontal) {
                    LazyHStack(alignment: .top, spacing: Theatre.tileSpacing) {
                        switch shelf.content {
                        case .loading:
                            ForEach(0..<Theatre.placeholderTiles, id: \.self) { _ in
                                TheatrePlaceholderTile(side: tileSide)
                            }
                        case .items(let items):
                            ForEach(Array(items.enumerated()), id: \.element.id) { index, item in
                                TheatreTile(
                                    item: item,
                                    focusID: .item(row: shelf.id, index: index),
                                    side: tileSide
                                )
                                .theatreTrail(anchor: .item(.item(row: shelf.id, index: index)))
                                .id(index)
                            }
                        }
                    }
                    .padding(.vertical, Theatre.shelfFocusRoom)
                }
                .contentMargins(.horizontal, Theatre.edgeMargin, for: .scrollContent)
                .theatreScrollTrailSource(.horizontal)
                .scrollIndicators(.hidden)
                .scrollClipDisabled()
                .theatreOnFocusChange { previous, focus in
                    guard model.focusMovedByKeyboard, case .item(shelf.id, let index) = focus else { return }
                    let from: Int? = if case .item(shelf.id, let index) = previous { index } else { nil }
                    guard from != index else { return }
                    withAnimation(Theatre.focusSpring) {
                        proxy.theatreReveal(index, from: from, count: shelf.items.count)
                    }
                }
            }
        }
    }
}

// MARK: - Buttons and rows

/// A big capsule button, like a page's Play and Shuffle. Focused, it grows, holding the More
/// menu's sheen.
struct TheatreActionButton: View {
    let button: TheatreButton
    @Environment(TheatreModel.self) private var model

    private var isFocused: Bool { model.shows(.action(button.id)) }

    var body: some View {
        Label(button.title, systemImage: button.systemImage)
            .font(Typography.theatreTileTitle)
            .foregroundStyle(button.isProminent ? Palette.onTheatreAccent : Palette.onPlayer)
            .padding(.horizontal, Spacing.xLarge)
            .padding(.vertical, Spacing.medium)
            .background {
                // Prominent, it's white; focused, it holds the More menu's sheen, on its own
                // glass rather than a lens behind it, which the glass would blur.
                Capsule()
                    .fill(Palette.theatreAccent)
                    .opacity(button.isProminent ? Opacity.opaque : isFocused ? Theatre.Glass.sheenOpacity : Opacity.hidden)
            }
            .glassEffect(.regular.interactive(), in: .capsule)
            .scaleEffect(isFocused ? Theatre.focusedControlScale : 1)
            .opacity(button.isEnabled ? Opacity.opaque : Opacity.inactive)
            .animation(Theatre.focusSpring, value: isFocused)
            .theatreFocusable(.action(button.id), menu: button.menu, lens: nil) { kind in
                if button.isEnabled { button.perform(kind) }
            }
            .accessibilityElement(children: .combine)
    }
}

/// A row of big buttons.
struct TheatreButtonRow: View {
    let buttons: [TheatreButton]

    var body: some View {
        HStack(spacing: Spacing.medium) {
            ForEach(buttons) { TheatreActionButton(button: $0) }
        }
    }
}

/// A song in a big list: its number, rank or artwork, the title and artist, and its length.
/// Focused, it lifts onto the More menu's sheen.
struct TheatreSongRow: View {
    let song: TheatreSong
    let focusID: TheatreFocusID

    @Environment(TheatreModel.self) private var model
    @Environment(PlayerController.self) private var player

    private var isFocused: Bool { model.shows(focusID) }

    private var isCurrent: Bool {
        guard let current = player.currentTrack else { return false }
        return song.track.id == current.id || CatalogPlayback.isCurrent(song.track, in: player)
    }

    var body: some View {
        HStack(spacing: Spacing.large) {
            leading
                .frame(width: Theatre.songRowArtwork, height: Theatre.songRowArtwork)
            VStack(alignment: .leading, spacing: Spacing.xxSmall) {
                Text(song.track.title)
                    .font(Typography.theatreTileTitle)
                    // The song playing stands out by weight, beside its moving bars.
                    .fontWeight(isCurrent ? .heavy : nil)
                if song.showsArtist {
                    Text(song.track.artist)
                        .font(Typography.theatreTileSubtitle)
                        .opacity(Opacity.secondaryOnMedia)
                }
            }
            .lineLimit(1)
            Spacer(minLength: Spacing.medium)
            if isCurrent {
                NowPlayingBars()
            }
            if let detail = song.detail {
                Text(detail)
                    .font(Typography.theatreTime)
                    .opacity(Opacity.secondaryOnMedia)
            }
        }
        .foregroundStyle(Palette.onPlayer)
        .padding(.horizontal, Spacing.large)
        .padding(.vertical, Spacing.small)
        // The More menu's sheen, which the list holding the row draws.
        .theatreSheenLens(focusID, shape: .row)
        .scaleEffect(isFocused ? Theatre.focusedRowScale : 1)
        .animation(Theatre.focusSpring, value: isFocused)
        .theatreEdgeBlur()
        .theatreFocusable(focusID, menu: song.menu, lens: nil, perform: song.play)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(isCurrent ? .isSelected : [])
    }

    @ViewBuilder private var leading: some View {
        switch song.leading {
        case .artwork:
            ArtworkView(url: song.track.artworkURL ?? song.track.largeArtworkURL, size: Theatre.songRowArtwork, cornerRadius: Radius.small)
        case .number(let number):
            Text(number, format: .number)
                .font(Typography.theatreTime)
                .opacity(Opacity.secondaryOnMedia)
        case .rank(let rank):
            Text(rank, format: .number)
                .font(Typography.theatreShelfTitle)
        }
    }
}

// MARK: - Small pieces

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

    init(key: String, label: LocalizedStringKey) {
        self.key = key
        self.label = label
    }

    init(_ hint: TheatreHint) {
        self.init(key: hint.key, label: hint.label)
    }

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

/// A control in Now Playing's dock: a symbol on the dock's glass. Play and Pause sits on a
/// white disc of its own; switched on (Shuffle, Repeat, Lyrics), a control holds a soft sheen.
/// A press dips it and swells it back, a new song sends a swell along the row, and focused it
/// grows in the dock's sheen.
struct TheatreControlButton: View {
    let control: StageControl
    let symbol: String
    let label: LocalizedStringKey
    var isPrimary = false
    var isOn = false
    var isEnabled = true
    var menu: TheatreMenuSource?
    /// Each new value sends a swell through the button, `waveIndex` steps after the first
    /// button's: a ripple along the row.
    var wave: AnyHashable?
    var waveIndex = 0
    let perform: () -> Void

    @Environment(TheatreModel.self) private var model
    @State private var presses = 0

    private var isFocused: Bool { model.shows(.control(control)) }

    private var side: CGFloat { isPrimary ? Theatre.stagePrimaryControlSide : Theatre.stageControlSide }

    var body: some View {
        TheatreControlFace(
            side: side,
            isPrimary: isPrimary,
            isOn: isOn,
            presses: presses,
            wave: wave,
            waveDelay: Double(waveIndex) * Theatre.Glass.waveStep
        ) {
            Image(systemName: symbol)
                .font(isPrimary ? Typography.theatrePrimaryControl : Typography.theatreDockControl)
                .contentTransition(.symbolEffect(.replace))
                .foregroundStyle(isPrimary ? Palette.onTheatreAccent : Palette.onPlayer)
        }
        .theatreDockLens(.control(control), shape: .control)
        .scaleEffect(isFocused ? Theatre.focusedControlScale : 1)
        .opacity(isEnabled ? Opacity.opaque : Opacity.inactive)
        .animation(Theatre.focusSpring, value: isFocused)
        .animation(Motion.standard, value: isOn)
        .theatreFocusable(.control(control), menu: menu, lens: nil) { _ in
            presses += 1
            if isEnabled { perform() }
        }
        .accessibilityElement()
        .accessibilityLabel(label)
        .accessibilityAddTraits(isOn ? .isSelected : [])
    }
}

/// A control's symbol and what's behind it: the primary control's white disc, or a sheen
/// while it's on. A press dips it, then swells it before it springs back; a wave swells it a
/// little, a moment after the control before it. The control keeps its place throughout.
private struct TheatreControlFace<Symbol: View>: View {
    let side: CGFloat
    let isPrimary: Bool
    let isOn: Bool
    let presses: Int
    let wave: AnyHashable?
    let waveDelay: Double
    @ViewBuilder let symbol: Symbol

    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    var body: some View {
        symbol
            .frame(width: side, height: side)
            .background {
                if isPrimary {
                    Circle().fill(Palette.theatreAccent)
                } else if isOn {
                    Circle().fill(.white.opacity(Theatre.Glass.sheenOpacity))
                        .transition(.scale.combined(with: .opacity))
                }
            }
            .modifier(TheatreControlSwell(
                presses: isReduceMotionEnabled ? 0 : presses,
                wave: isReduceMotionEnabled ? nil : wave,
                waveDelay: waveDelay
            ))
    }
}

/// A press's dip and swell, and a wave's swell a moment after the control before it, each
/// scaling the control on its own so the two can overlap.
private struct TheatreControlSwell: ViewModifier {
    let presses: Int
    let wave: AnyHashable?
    let waveDelay: Double

    func body(content: Content) -> some View {
        let delay = waveDelay
        content
            .keyframeAnimator(initialValue: CGFloat(1), trigger: presses) { view, swell in
                view.scaleEffect(swell)
            } keyframes: { _ in
                CubicKeyframe(Theatre.Glass.pressDip, duration: Theatre.Glass.pressDipDuration)
                CubicKeyframe(Theatre.Glass.pressSwell, duration: Theatre.Glass.pressSwellDuration)
                SpringKeyframe(1, duration: Theatre.Glass.pressSettle, spring: .bouncy)
            }
            .keyframeAnimator(initialValue: CGFloat(1), trigger: wave) { view, swell in
                view.scaleEffect(swell)
            } keyframes: { _ in
                LinearKeyframe(1, duration: delay)
                CubicKeyframe(Theatre.Glass.waveSwell, duration: Theatre.Glass.waveRise)
                SpringKeyframe(1, duration: Theatre.Glass.waveSettle, spring: .bouncy)
            }
    }
}

/// Theatre Mode's own spinner: an arc of white turning, in place of the system's. It turns on
/// a repeating animation, which runs without redrawing the view every frame.
struct TheatreSpinner: View {
    var side: CGFloat = Theatre.spinnerSide

    @State private var isTurning = false

    private var lineWidth: CGFloat { side * Theatre.spinnerLineFraction }

    var body: some View {
        Circle()
            .trim(from: 0, to: Theatre.spinnerArc)
            .stroke(Palette.onPlayer, style: StrokeStyle(lineWidth: lineWidth, lineCap: .round))
            .rotationEffect(.degrees(isTurning ? 360 : 0))
            .animation(.linear(duration: Theatre.spinnerTurn).repeatForever(autoreverses: false), value: isTurning)
            .padding(lineWidth / 2)
            .onAppear { isTurning = true }
        .frame(width: side, height: side)
        .accessibilityElement()
        .accessibilityLabel("Loading")
    }
}

/// Loading, empty and failed pages, large and centered.
struct TheatreStatusView: View {
    enum Status {
        case loading(LocalizedStringKey)
        case empty(title: LocalizedStringKey, systemImage: String, message: LocalizedStringKey)
        case failed(AppError)
    }

    let status: Status
    @Environment(\.theatreFeatherArrival) private var arrival

    private var isLoading: Bool {
        if case .loading = status { true } else { false }
    }

    var body: some View {
        VStack(spacing: Spacing.large) {
            switch status {
            case .loading(let message):
                TheatreSpinner()
                Text(message)
                    .font(Typography.theatreHeroSubtitle)
            case .empty(let title, let systemImage, let message):
                Image(systemName: systemImage)
                    .font(Typography.theatreTileSymbol)
                Text(title)
                    .font(Typography.theatreStageArtist.weight(.bold))
                Text(message)
                    .font(Typography.theatreTileTitle)
                    .multilineTextAlignment(.center)
                    .opacity(Opacity.secondaryOnMedia)
            case .failed(let error):
                Image(systemName: error.systemImage)
                    .font(Typography.theatreTileSymbol)
                Text(error.title)
                    .font(Typography.theatreStageArtist.weight(.bold))
                Text(error.message)
                    .font(Typography.theatreTileTitle)
                    .multilineTextAlignment(.center)
                    .opacity(Opacity.secondaryOnMedia)
            }
        }
        .foregroundStyle(Palette.onPlayer)
        .frame(maxWidth: Theatre.heroTextMaxWidth)
        .padding(Theatre.edgeMargin)
        // It arrives with the page's items, as one.
        .theatreFeather()
        // Done loading, the page's items arrive in their turn as they come in, as they
        // would have with the page.
        .onAppear {
            if isLoading { arrival?.beginLoading() }
        }
        .onChange(of: isLoading) { _, isLoading in
            if isLoading { arrival?.beginLoading() } else { arrival?.endLoading() }
        }
        .onDisappear {
            if isLoading { arrival?.endLoading() }
        }
    }
}

// MARK: - Entrance

extension View {
    /// Part of Theatre Mode's entrance: hidden until it arrives, then rising into place a
    /// little after the part before it.
    func cascade(step: Int) -> some View {
        modifier(TheatreCascade(step: step))
    }
}

private struct TheatreCascade: ViewModifier {
    let step: Int
    @Environment(TheatreModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    func body(content: Content) -> some View {
        content
            .opacity(model.hasArrived ? Opacity.opaque : Opacity.hidden)
            .offset(y: model.hasArrived || isReduceMotionEnabled ? 0 : Theatre.cascadeOffset)
            .animation(Theatre.enter.delay(Double(step) * Theatre.cascadeStep), value: model.hasArrived)
    }
}
#endif
