#if os(macOS)
import SwiftUI

/// What a page's hero says when no tile is focused.
struct TheatreHeroContent {
    var eyebrow: LocalizedStringKey?
    let title: String
    var subtitle = ""
    var artworkURL: URL?
}

// MARK: - Shelves

/// A console-style page of shelves: a hero telling the story of whatever's focused, over its
/// artwork drifting behind the window, and shelves of big tiles below. Everything scrolls as one
/// page, up under the top bar, where it blurs away progressively; the hero fades out as the
/// shelves rise past it, and the focused shelf settles just under the bar. Home, Discover,
/// Playlists and an artist's page are all made of it.
struct TheatreShelvesPage: View {
    let key: TheatrePageKey
    let size: CGSize
    let hero: TheatreHeroContent
    var buttons: [TheatreButton] = []
    let shelves: [TheatreShelf]
    /// The page's one shelf wraps into a grid instead of scrolling sideways, as Playlists does.
    var wrapsShelves = false
    /// Shown in place of the shelves when there are none.
    var status: TheatreStatusView.Status?

    @Environment(TheatreModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    /// How far the hero has faded as the page scrolls up past it, from 0 to 1.
    @State private var heroFade: Double = 0

    private var tileSide: CGFloat {
        min(max(size.height * Theatre.tileHeightFraction, Theatre.tileMinSide), Theatre.tileMaxSide)
    }

    /// The hero's height below the top bar.
    private var heroHeight: CGFloat { size.height * Theatre.heroHeightFraction - Theatre.topBarHeight }

    private var buttonRowID: String { "\(key).buttons" }

    /// Tiles across a wrapped shelf.
    private var columns: Int {
        let width = size.width - Theatre.edgeMargin * 2 + Theatre.tileSpacing
        return max(Int(width / (tileSide + Theatre.tileSpacing)), 1)
    }

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView(.vertical) {
                LazyVStack(alignment: .leading, spacing: Theatre.shelfSpacing) {
                    heroView
                        .frame(height: heroHeight, alignment: .bottomLeading)
                        // Steps out of the way as the shelves rise past it, drifting up a
                        // little faster than the page.
                        .opacity(1 - heroFade)
                        .offset(y: isReduceMotionEnabled ? 0 : -heroFade * heroHeight * Theatre.heroScrollDrift)
                        .theatreEdgeBlur()
                        .id(Self.heroID)
                        .cascade(step: 1)
                    if let status, shelves.isEmpty {
                        TheatreStatusView(status: status)
                            .frame(maxWidth: .infinity)
                            .theatreEdgeBlur()
                            .cascade(step: 2)
                    }
                    ForEach(Array(shelves.enumerated()), id: \.element.id) { index, shelf in
                        Group {
                            if wrapsShelves {
                                grid(shelf)
                            } else {
                                TheatreShelfRow(shelf: shelf, tileSide: tileSide)
                            }
                        }
                        // Its title and tiles follow the page's springs one by one: moving the
                        // whole shelf would move its scroll view, an AppKit view, every frame.
                        .id(shelf.id)
                        .cascade(step: 2 + index)
                    }
                }
                .scrollTargetLayout()
                // Room under the last shelf, so it too can rise to the top.
                .padding(.bottom, max(size.height - Theatre.topBarHeight - tileSide * 2, 0))
            }
            .scrollIndicators(.hidden)
            .theatreScrollTrailSource(.vertical)
            .theatreTopBarRoom()
            .onScrollGeometryChange(for: Double.self) { [fadeDistance = heroHeight * Theatre.heroFadeDistanceFraction] geometry in
                let scrolled = geometry.contentOffset.y + geometry.contentInsets.top
                let fade = min(max(scrolled / max(fadeDistance, 1), 0), 1)
                // In steps, so the page isn't rebuilt on every frame of a scroll.
                return (fade * Theatre.heroFadeSteps).rounded() / Theatre.heroFadeSteps
            } action: { _, fade in
                heroFade = fade
            }
            .theatreOnFocusChange { _, focus in
                guard model.focusMovedByKeyboard else { return }
                scroll(to: focus, with: proxy)
            }
        }
        .theatreRows(focusRows, for: key)
        .background {
            // Read by a view of its own, so a focus move doesn't redraw the page.
            TheatreFocusReader { focus in
                let url = focusedItem(for: focus)?.artworkURL ?? hero.artworkURL
                Color.clear.task(id: url) {
                    // The backdrop follows the focus once it rests, so racing along a shelf
                    // doesn't redraw the blur under every tile it passes.
                    guard url != nil, url != model.ambientURL else { return }
                    try? await Task.sleep(for: Theatre.backdropFocusDelay)
                    guard !Task.isCancelled else { return }
                    model.ambientURL = url
                }
            }
        }
    }

    // MARK: Hero

    private var heroView: some View {
        // Only the hero redraws as the focus moves, not the shelves under it.
        TheatreFocusReader { focus in
            heroView(focus: focus)
        }
    }

    private func heroView(focus: TheatreFocusID?) -> some View {
        let focused = focusedItem(for: focus)
        return ZStack(alignment: .bottomLeading) {
            if let focused {
                TheatreHeroText(
                    eyebrow: focusedShelf(for: focus)?.title,
                    title: focused.title,
                    subtitle: focused.subtitle
                ) {
                    hints(focused.hints)
                }
                .id(focused.id)
                .transition(heroTransition)
            } else {
                TheatreHeroText(eyebrow: hero.eyebrow, title: hero.title, subtitle: hero.subtitle) {
                    if buttons.isEmpty {
                        EmptyView()
                    } else {
                        TheatreButtonRow(buttons: buttons)
                    }
                }
                .id("page")
                .transition(heroTransition)
            }
        }
        .animation(Theatre.heroChange, value: focused?.id)
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, Theatre.edgeMargin)
        .padding(.bottom, Spacing.xLarge)
    }

    private func hints(_ hints: [TheatreHint]) -> some View {
        HStack(spacing: Spacing.large) {
            ForEach(hints) { TheatreKeyHint($0) }
        }
    }

    private var heroTransition: AnyTransition {
        isReduceMotionEnabled
            ? .opacity
            : .asymmetric(
                insertion: .opacity.combined(with: .offset(y: Spacing.large)),
                removal: .opacity.combined(with: .offset(y: -Spacing.small))
            )
    }

    // MARK: Grid

    private func grid(_ shelf: TheatreShelf) -> some View {
        LazyVGrid(
            columns: Array(repeating: GridItem(.fixed(tileSide), spacing: Theatre.tileSpacing, alignment: .top), count: columns),
            alignment: .leading,
            spacing: Theatre.shelfSpacing
        ) {
            ForEach(Array(shelf.items.enumerated()), id: \.element.id) { index, item in
                TheatreTile(
                    item: item,
                    focusID: .item(row: shelf.id, index: index),
                    side: tileSide
                )
                .theatreTrail(anchor: .item(.item(row: shelf.id, index: index)))
                .id("\(shelf.id).\(index)")
            }
        }
        .padding(.horizontal, Theatre.edgeMargin)
        .padding(.vertical, Theatre.shelfFocusRoom)
    }

    // MARK: Focus

    private var focusRows: [TheatreFocusRow] {
        var rows: [TheatreFocusRow] = []
        if !buttons.isEmpty {
            rows.append(TheatreFocusRow(id: buttonRowID, items: buttons.map { .action($0.id) }))
        }
        for shelf in shelves where !shelf.items.isEmpty {
            if wrapsShelves {
                // A grid's rows, each a row of its own for the arrows.
                let indices = Array(shelf.items.indices)
                for start in stride(from: 0, to: indices.count, by: columns) {
                    let chunk = indices[start..<min(start + columns, indices.count)]
                    rows.append(TheatreFocusRow(id: "\(shelf.id).\(start)", items: chunk.map { .item(row: shelf.id, index: $0) }))
                }
            } else if let row = shelf.focusRow {
                rows.append(row)
            }
        }
        return rows
    }

    private func focusedShelf(for focus: TheatreFocusID?) -> TheatreShelf? {
        guard case .item(let shelfID, _) = focus else { return nil }
        return shelves.first { $0.id == shelfID }
    }

    private func focusedItem(for focus: TheatreFocusID?) -> TheatreItem? {
        guard case .item(_, let index) = focus, let items = focusedShelf(for: focus)?.items,
              items.indices.contains(index) else { return nil }
        return items[index]
    }

    /// The first shelf, and the buttons above it, show the hero; any other shelf rises to just
    /// under the bar.
    private func scroll(to focus: TheatreFocusID?, with proxy: ScrollViewProxy) {
        let target: String
        switch focus {
        case .action(let id) where buttons.contains(where: { $0.id == id }):
            target = Self.heroID
        case .item(let shelfID, let index):
            guard let shelfIndex = shelves.firstIndex(where: { $0.id == shelfID }) else { return }
            if wrapsShelves {
                target = index < columns ? Self.heroID : "\(shelfID).\(index)"
            } else {
                target = shelfIndex == 0 ? Self.heroID : shelfID
            }
        default:
            return
        }
        withAnimation(Theatre.screenChange) {
            proxy.scrollTo(target, anchor: wrapsShelves && target != Self.heroID ? .center : .top)
        }
    }

    private static let heroID = "hero"
}

/// The hero's words: a small capital eyebrow, a huge title, a subtitle, and a line beneath for
/// hints or buttons.
struct TheatreHeroText<Footer: View>: View {
    let eyebrow: LocalizedStringKey?
    let title: String
    let subtitle: String
    @ViewBuilder var footer: Footer

    var body: some View {
        VStack(alignment: .leading, spacing: Spacing.medium) {
            if let eyebrow {
                Text(eyebrow)
                    .font(Typography.theatreEyebrow)
                    .textCase(.uppercase)
                    .tracking(Theatre.eyebrowTracking)
                    .foregroundStyle(Palette.theatreAccent)
                    .theatreFeather()
            }
            // Each line arrives in its turn with the page's items.
            Text(title)
                .font(Typography.theatreDisplay)
                .lineLimit(2)
                .minimumScaleFactor(Theatre.titleMinimumScale)
                .theatreFeather()
            if !subtitle.isEmpty {
                Text(subtitle)
                    .font(Typography.theatreHeroSubtitle)
                    .lineLimit(2)
                    .opacity(Opacity.secondaryOnMedia)
                    .theatreFeather()
            }
            footer
                .padding(.top, Spacing.xSmall)
                .theatreFeather()
        }
        .foregroundStyle(Palette.onPlayer)
        .frame(maxWidth: Theatre.heroTextMaxWidth, alignment: .leading)
        .shadow(color: Palette.shadow, radius: Elevation.shadowRadius)
    }
}

// MARK: - Song list

/// What a song list's header shows.
struct TheatreListHeader {
    var eyebrow: LocalizedStringKey?
    let title: String
    var subtitle = ""
    var artworkURL: URL?
    /// The artwork's small image, shown in its place at once while the full-size one loads,
    /// so the header arrives with its picture rather than gaining it after the songs.
    var artworkPreviewURL: URL?
    var symbol = "music.note.list"
    /// A genre's color, in place of artwork.
    var tint: Color?
}

/// A console-style song list, like an album's or a playlist's: the header on the left (artwork,
/// title and big buttons), and the songs on the right as big rows the arrows move through,
/// scrolling up under the top bar's progressive blur. → crosses from the buttons to the songs,
/// and ← back.
struct TheatreListPage<Accessory: View>: View {
    let key: TheatrePageKey
    let size: CGSize
    let header: TheatreListHeader
    var buttons: [TheatreButton] = []
    /// Focusable things above the buttons, like Search's field.
    var accessoryFocus: [TheatreFocusID] = []
    let songs: LoadState<[TheatreSong]>
    let empty: TheatreStatusView.Status
    var loadingMessage: LocalizedStringKey = "Loading songs…"
    @ViewBuilder var accessory: Accessory

    @Environment(TheatreModel.self) private var model

    private var headerWidth: CGFloat {
        min(max(size.width * Theatre.listHeaderWidthFraction, Theatre.listHeaderMinWidth), Theatre.listHeaderMaxWidth)
    }

    private var artworkSide: CGFloat {
        min(headerWidth, size.height * Theatre.listArtworkHeightFraction)
    }

    private var songRowID: String { "\(key).songs" }

    var body: some View {
        // The list brings its own room for a focused row to grow into.
        HStack(alignment: .top, spacing: Theatre.stageSpacing - Theatre.rowFocusRoom) {
            headerColumn
                .frame(width: headerWidth)
                .padding(.top, Theatre.topBarHeight)
                .cascade(step: 1)
            list
                .cascade(step: 2)
        }
        .padding(.leading, Theatre.edgeMargin)
        .frame(width: size.width, height: size.height, alignment: .topLeading)
        .theatreRows(focusRows, for: key)
        .task(id: header.artworkURL ?? songs.value?.first?.track.largeArtworkURL) {
            if let url = header.artworkURL ?? songs.value?.first.flatMap({ $0.track.largeArtworkURL ?? $0.track.artworkURL }) {
                model.ambientURL = url
            }
        }
    }

    private var headerColumn: some View {
        VStack(alignment: .leading, spacing: Spacing.large) {
            Group {
                if let tint = header.tint {
                    RoundedRectangle(cornerRadius: Theatre.stageCornerRadius, style: .continuous)
                        .fill(tint.gradient)
                        .overlay {
                            Image(systemName: header.symbol)
                                .font(Typography.theatreDisplay)
                                .foregroundStyle(Palette.onPlayer)
                        }
                } else if header.artworkURL != nil || accessoryFocus.isEmpty {
                    ArtworkView(
                        url: header.artworkURL,
                        cornerRadius: Theatre.stageCornerRadius,
                        placeholderSymbol: header.symbol,
                        previewURL: header.artworkPreviewURL
                    )
                }
            }
            .frame(width: artworkSide, height: artworkSide)
            .shadow(color: Palette.shadow, radius: Theatre.focusShadowRadius, y: Theatre.focusShadowOffsetY)
            // The header's parts arrive in their turns with the songs.
            .theatreFeather()

            VStack(alignment: .leading, spacing: Spacing.small) {
                if let eyebrow = header.eyebrow {
                    Text(eyebrow)
                        .font(Typography.theatreEyebrow)
                        .textCase(.uppercase)
                        .tracking(Theatre.eyebrowTracking)
                        .foregroundStyle(Palette.theatreAccent)
                }
                Text(header.title)
                    .font(Typography.theatreStageTitle)
                    .lineLimit(3)
                    .minimumScaleFactor(Theatre.titleMinimumScale)
                if !header.subtitle.isEmpty {
                    Text(header.subtitle)
                        .font(Typography.theatreTileTitle)
                        .lineLimit(2)
                        .opacity(Opacity.secondaryOnMedia)
                }
            }
            .theatreFeather()
            accessory
                .theatreFeather()
            ViewThatFits(in: .horizontal) {
                TheatreButtonRow(buttons: buttons)
                VStack(alignment: .leading, spacing: Spacing.medium) {
                    ForEach(buttons) { TheatreActionButton(button: $0) }
                }
            }
        }
        .foregroundStyle(Palette.onPlayer)
    }

    @ViewBuilder private var list: some View {
        switch songs {
        case .idle, .loading:
            TheatreStatusView(status: .loading(loadingMessage))
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        case .failed(let error):
            TheatreStatusView(status: .failed(error))
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        case .loaded(let songs) where songs.isEmpty:
            TheatreStatusView(status: empty)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        case .loaded(let songs):
            ScrollViewReader { proxy in
                ScrollView(.vertical) {
                    LazyVStack(spacing: Spacing.xSmall) {
                        ForEach(Array(songs.enumerated()), id: \.element.id) { index, song in
                            TheatreSongRow(song: song, focusID: .item(row: songRowID, index: index))
                                .theatreTrail(anchor: .item(.item(row: songRowID, index: index)))
                                .id(index)
                        }
                    }
                    // The focus is the More menu's flat sheen, bouncing from song to song.
                    .theatreLensHost(
                        TheatreSheenLensKey.self,
                        material: .sheen,
                        pressSerial: model.activation?.serial ?? 0,
                        fadesUnderTopBar: true
                    )
                    .padding(.leading, Theatre.rowFocusRoom)
                    .padding(.trailing, Theatre.edgeMargin)
                    .padding(.vertical, Spacing.large)
                }
                .scrollIndicators(.hidden)
                .theatreScrollTrailSource(.vertical)
                .theatreTopBarRoom()
                .theatreOnFocusChange { previous, focus in
                    guard model.focusMovedByKeyboard, case .item(songRowID, let index) = focus else { return }
                    let from: Int? = if case .item(songRowID, let index) = previous { index } else { nil }
                    withAnimation(Theatre.focusSpring) {
                        proxy.theatreReveal(index, from: from, count: songs.count)
                    }
                }
            }
        }
    }

    private var focusRows: [TheatreFocusRow] {
        let songCount = songs.value?.count ?? 0
        let firstSong: TheatreFocusID? = songCount > 0 ? .item(row: songRowID, index: 0) : nil
        let firstHeaderItem = accessoryFocus.first ?? buttons.first.map { .action($0.id) }
        var rows: [TheatreFocusRow] = accessoryFocus.enumerated().map { index, item in
            TheatreFocusRow(id: "\(key).accessory.\(index)", items: [item], trailingExit: firstSong)
        }
        if !buttons.isEmpty {
            rows.append(TheatreFocusRow(id: "\(key).buttons", items: buttons.map { .action($0.id) }, trailingExit: firstSong))
        }
        rows += (0..<songCount).map { index in
            TheatreFocusRow(id: "\(songRowID).\(index)", items: [.item(row: songRowID, index: index)], leadingExit: firstHeaderItem)
        }
        return rows
    }
}

extension TheatreListPage where Accessory == EmptyView {
    init(
        key: TheatrePageKey,
        size: CGSize,
        header: TheatreListHeader,
        buttons: [TheatreButton] = [],
        songs: LoadState<[TheatreSong]>,
        empty: TheatreStatusView.Status,
        loadingMessage: LocalizedStringKey = "Loading songs…"
    ) {
        self.init(
            key: key,
            size: size,
            header: header,
            buttons: buttons,
            songs: songs,
            empty: empty,
            loadingMessage: loadingMessage
        ) {
            EmptyView()
        }
    }
}

extension View {
    /// Leaves room for the top bar, which Theatre Mode draws over every page. What scrolls
    /// under it is blurred by `TheatreTopBlur`, so the system's own edge effect stays off.
    func theatreTopBarRoom() -> some View {
        safeAreaBar(edge: .top, spacing: Spacing.none) {
            Color.clear
                .frame(height: Theatre.topBarHeight)
                .allowsHitTesting(false)
        }
        .scrollEdgeEffectHidden(true, for: .top)
    }
}

/// Play and Shuffle for a list of songs.
extension [TheatreButton] {
    static func playShuffle(_ prefix: String, isEnabled: Bool, play: @escaping (Bool) -> Void) -> [TheatreButton] {
        [
            TheatreButton(id: "\(prefix).play", title: "Play", systemImage: "play.fill", isProminent: true, isEnabled: isEnabled) { _ in
                play(false)
            },
            TheatreButton(id: "\(prefix).shuffle", title: "Shuffle", systemImage: "shuffle", isEnabled: isEnabled) { _ in
                play(true)
            },
        ]
    }
}
#endif
