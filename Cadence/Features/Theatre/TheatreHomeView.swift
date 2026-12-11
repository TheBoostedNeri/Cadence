#if os(macOS)
import SwiftData
import SwiftUI

/// A Theatre Mode shelf: a titled row of big tiles.
struct TheatreShelf: Identifiable {
    enum Content {
        case loading
        case items([TheatreItem])
    }

    let id: String
    let title: LocalizedStringKey
    let content: Content

    var items: [TheatreItem] {
        if case .items(let items) = content { items } else { [] }
    }
}

/// Theatre Mode's Home, like a console's: a hero telling the story of whatever's focused, over
/// its artwork drifting behind the whole window, and shelves of big tiles below. The arrows
/// move between tiles and shelves, and the focused shelf rises to sit just under the hero
/// while the ones above fade away beneath it.
struct TheatreHomeView: View {
    let size: CGSize
    let artworkNamespace: Namespace.ID

    @Environment(TheatreModel.self) private var model
    @Environment(HomeFeed.self) private var feed
    @Environment(ServiceHub.self) private var hub
    @Environment(LibraryStore.self) private var library
    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    @Query(sort: \RecentPlay.lastPlayedAt, order: .reverse) private var recentPlays: [RecentPlay]
    @State private var playlistError: AppError?

    private var tileSide: CGFloat {
        min(max(size.height * Theatre.tileHeightFraction, Theatre.tileMinSide), Theatre.tileMaxSide)
    }

    private var heroHeight: CGFloat { size.height * Theatre.heroHeightFraction }

    var body: some View {
        let shelves = shelves
        VStack(alignment: .leading, spacing: Spacing.none) {
            hero(shelves: shelves)
                .frame(height: heroHeight, alignment: .bottomLeading)
                .cascade(step: 1)
            shelfList(shelves)
                .cascade(step: 2)
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
        .onChange(of: shelves.map(slot), initial: true) { _, slots in
            model.shelves = slots.compactMap { $0 }
        }
        .task(id: focusedItem(in: shelves)?.artworkURL) {
            // The backdrop follows the focus once it rests, so racing along a shelf doesn't
            // redraw the blur under every tile it passes.
            let url = focusedItem(in: shelves)?.artworkURL ?? feed.hero(recentTracks: recentTracks)?.tracks.first?.largeArtworkURL
            guard url != nil, url != model.homeBackdropURL else { return }
            try? await Task.sleep(for: Theatre.backdropFocusDelay)
            guard !Task.isCancelled else { return }
            model.homeBackdropURL = url
        }
        .onChange(of: model.activation) { _, activation in
            guard let activation, case .tile = activation.target else { return }
            activate(activation, in: shelves)
        }
        .task(id: hub.connectionKey) { await feed.load(force: false) }
        .task { await feed.loadTrending(force: false) }
        .errorAlert($playlistError)
    }

    // MARK: Hero

    @ViewBuilder private func hero(shelves: [TheatreShelf]) -> some View {
        let focused = focusedItem(in: shelves)
        let shelfTitle = focusedShelf(in: shelves)?.title
        ZStack(alignment: .bottomLeading) {
            if let focused {
                heroText(
                    eyebrow: shelfTitle,
                    title: focused.title,
                    subtitle: focused.subtitle,
                    kind: focused.kind
                )
                .id(focused.id)
                .transition(heroTransition)
            } else if let feature = feed.hero(recentTracks: recentTracks), let track = feature.tracks.first {
                heroText(eyebrow: feature.eyebrow, title: track.title, subtitle: track.artist, kind: nil)
                    .id("feature")
                    .transition(heroTransition)
            } else {
                heroText(eyebrow: "Theatre", title: String(localized: "Cadence"), subtitle: hub.catalog.connectPrompt, kind: nil)
                    .id("empty")
                    .transition(heroTransition)
            }
        }
        .animation(Theatre.heroChange, value: focused?.id)
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, Theatre.edgeMargin)
        .padding(.bottom, Spacing.xLarge)
    }

    private var heroTransition: AnyTransition {
        isReduceMotionEnabled
            ? .opacity
            : .asymmetric(
                insertion: .opacity.combined(with: .offset(y: Spacing.large)),
                removal: .opacity.combined(with: .offset(y: -Spacing.small))
            )
    }

    private func heroText(eyebrow: LocalizedStringKey?, title: String, subtitle: String, kind: TheatreItem.Kind?) -> some View {
        VStack(alignment: .leading, spacing: Spacing.medium) {
            if let eyebrow {
                Text(eyebrow)
                    .font(Typography.theatreEyebrow)
                    .textCase(.uppercase)
                    .tracking(Theatre.eyebrowTracking)
                    .foregroundStyle(Palette.brand)
            }
            Text(title)
                .font(Typography.theatreDisplay)
                .lineLimit(2)
                .minimumScaleFactor(Theatre.titleMinimumScale)
            Text(subtitle)
                .font(Typography.theatreHeroSubtitle)
                .lineLimit(1)
                .opacity(Opacity.secondaryOnMedia)
            if let kind {
                hints(for: kind)
                    .padding(.top, Spacing.xSmall)
            }
        }
        .foregroundStyle(Palette.onPlayer)
        .frame(maxWidth: Theatre.heroTextMaxWidth, alignment: .leading)
        .shadow(color: Palette.shadow, radius: Elevation.shadowRadius)
    }

    @ViewBuilder private func hints(for kind: TheatreItem.Kind) -> some View {
        HStack(spacing: Spacing.large) {
            switch kind {
            case .track:
                TheatreKeyHint(key: "↩", label: "Play")
            case .playlist:
                TheatreKeyHint(key: "↩", label: "Play")
                TheatreKeyHint(key: "⇧↩", label: "Shuffle")
            case .retry:
                TheatreKeyHint(key: "↩", label: "Try Again")
            }
            TheatreKeyHint(key: "space", label: player.isPlaying ? "Pause" : "Play/Pause")
        }
    }

    // MARK: Shelves

    private func shelfList(_ shelves: [TheatreShelf]) -> some View {
        ScrollViewReader { proxy in
            ScrollView(.vertical) {
                LazyVStack(alignment: .leading, spacing: Theatre.shelfSpacing) {
                    ForEach(Array(shelves.enumerated()), id: \.element.id) { index, shelf in
                        TheatreShelfRow(shelf: shelf, tileSide: tileSide, artworkNamespace: artworkNamespace)
                            .id(shelf.id)
                            .cascade(step: 3 + index)
                            .scrollTransition(.interactive, axis: .vertical) { content, phase in
                                content
                                    .opacity(phase.value < 0 ? Theatre.departingShelfOpacity : 1)
                                    .scaleEffect(phase.value < 0 ? Theatre.departingShelfScale : 1, anchor: .bottom)
                            }
                    }
                }
                .scrollTargetLayout()
                // Room under the last shelf, so it too can rise to the top.
                .padding(.bottom, max(size.height - heroHeight - tileSide * 2, 0))
            }
            .scrollIndicators(.hidden)
            .scrollClipDisabled()
            .onChange(of: model.focus) { _, focus in
                guard model.focusMovedByKeyboard, case .tile(let shelfID, _) = focus else { return }
                withAnimation(Theatre.screenChange) {
                    proxy.scrollTo(shelfID, anchor: .top)
                }
            }
        }
        .mask {
            // Shelves fade out as they rise under the hero rather than being cut off.
            LinearGradient(
                stops: [.init(color: .clear, location: 0), .init(color: .black, location: Theatre.shelfFadeLength)],
                startPoint: .top,
                endPoint: .bottom
            )
            .padding(.top, -Theatre.shelfFocusRoom)
        }
    }

    private var recentTracks: [Track] { feed.recentTracks(from: recentPlays) }

    /// Home's shelves, as on Home itself: personal shelves when the service is connected,
    /// Trending either way. Shelves the service doesn't support are left out, and empty ones
    /// disappear.
    private var shelves: [TheatreShelf] {
        var shelves: [TheatreShelf] = []
        if !recentTracks.isEmpty {
            shelves.append(trackShelf("recents", "Continue Listening", .loaded(recentTracks)))
        }
        if hub.catalog.isConnected {
            if let playlists = playlistShelf { shelves.append(playlists) }
            if feed.supports(.likedSongs) {
                shelves.append(trackShelf("liked", "Liked Music", feed.liked))
            }
            let onRepeat = feed.onRepeatTracks(from: recentPlays)
            if !onRepeat.isEmpty {
                shelves.append(trackShelf("onRepeat", "On Repeat", .loaded(onRepeat)))
            }
            if feed.supports(.recentlyAdded) {
                shelves.append(trackShelf("recentlyAdded", "Recently Added", feed.recentlyAdded.map { $0.map(\.track) }))
            }
            if feed.supports(.newFromSubscriptions) {
                shelves.append(trackShelf("subscriptions", "New From Your Subscriptions", feed.subscriptionUploads))
            }
        }
        if showsTrending {
            shelves.append(trackShelf("trending", "Trending Now", feed.trending))
        }
        return shelves.filter { shelf in
            if case .items(let items) = shelf.content { !items.isEmpty } else { true }
        }
    }

    /// Signed out without an API key, the hero already explains what's missing; signed in,
    /// the chart is a bonus, so a problem just hides it.
    private var showsTrending: Bool {
        guard case .failed(let error) = feed.trending else { return true }
        return !(error.offersAccountConnection || hub.catalog.isConnected)
    }

    private func trackShelf(_ id: String, _ title: LocalizedStringKey, _ state: LoadState<[Track]>) -> TheatreShelf {
        switch state {
        case .idle, .loading:
            return TheatreShelf(id: id, title: title, content: .loading)
        case .failed(let error):
            let retry = TheatreItem(
                id: "\(id)-retry",
                title: error.title,
                subtitle: String(localized: "Try Again"),
                artworkURL: nil,
                kind: .retry(error)
            )
            return TheatreShelf(id: id, title: title, content: .items([retry]))
        case .loaded(let tracks):
            let queue = Array(tracks.prefix(Theatre.shelfLimit))
            let items = queue.enumerated().map { index, track in
                TheatreItem(
                    id: "\(id)-\(index)-\(track.id)",
                    title: track.title,
                    subtitle: track.artist,
                    artworkURL: track.largeArtworkURL ?? track.artworkURL,
                    kind: .track(queue: queue, index: index)
                )
            }
            return TheatreShelf(id: id, title: title, content: .items(items))
        }
    }

    private var playlistShelf: TheatreShelf? {
        switch library.playlists {
        case .idle, .loading:
            return TheatreShelf(id: "playlists", title: "Your Playlists", content: .loading)
        case .failed(let error):
            let retry = TheatreItem(id: "playlists-retry", title: error.title, subtitle: String(localized: "Try Again"), artworkURL: nil, kind: .retry(error))
            return TheatreShelf(id: "playlists", title: "Your Playlists", content: .items([retry]))
        case .loaded(let playlists):
            let items = playlists.prefix(Theatre.shelfLimit).map { playlist in
                TheatreItem(
                    id: "playlist-\(playlist.id)",
                    title: playlist.title,
                    subtitle: String(localized: "\(playlist.itemCount) songs"),
                    artworkURL: playlist.largeArtworkURL ?? playlist.artworkURL,
                    kind: .playlist(playlist)
                )
            }
            return TheatreShelf(id: "playlists", title: "Your Playlists", content: .items(items))
        }
    }

    /// What the arrows can reach on a shelf: none of a loading one's placeholders.
    private func slot(_ shelf: TheatreShelf) -> TheatreModel.ShelfSlot? {
        shelf.items.isEmpty ? nil : TheatreModel.ShelfSlot(id: shelf.id, count: shelf.items.count)
    }

    private func focusedShelf(in shelves: [TheatreShelf]) -> TheatreShelf? {
        guard case .tile(let shelfID, _) = model.focus else { return nil }
        return shelves.first { $0.id == shelfID }
    }

    private func focusedItem(in shelves: [TheatreShelf]) -> TheatreItem? {
        guard case .tile(_, let index) = model.focus, let items = focusedShelf(in: shelves)?.items,
              items.indices.contains(index) else { return nil }
        return items[index]
    }

    // MARK: Acting

    private func activate(_ activation: TheatreActivation, in shelves: [TheatreShelf]) {
        guard case .tile(let shelfID, let index) = activation.target,
              let shelf = shelves.first(where: { $0.id == shelfID }),
              shelf.items.indices.contains(index) else { return }
        switch shelf.items[index].kind {
        case .track(let queue, let start):
            if activation.isShuffled {
                player.play(queue.shuffled())
            } else {
                player.play(queue, startingAt: start)
            }
            showStage(from: activation.target)
        case .playlist(let playlist):
            Task {
                do {
                    let tracks = try await library.entries(in: playlist).map(\.track)
                    guard !tracks.isEmpty else { return }
                    player.play(activation.isShuffled ? tracks.shuffled() : tracks)
                    showStage(from: activation.target)
                } catch where !error.isCancellation {
                    playlistError = AppError(error)
                } catch {}
            }
        case .retry:
            Task { await retry(shelfID) }
        }
    }

    private func showStage(from tile: TheatreFocusID) {
        model.launchTile = tile
        router.theatreScreen = .stage
    }

    private func retry(_ shelfID: String) async {
        switch shelfID {
        case "playlists": await library.loadPlaylists()
        case "liked": await feed.loadLiked(force: true)
        case "recentlyAdded": await feed.loadRecentlyAdded(force: true)
        case "subscriptions": await feed.loadSubscriptionUploads(force: true)
        case "trending": await feed.loadTrending(force: true)
        default: break
        }
    }
}

/// One shelf: its title, then its tiles in a row that slides to keep the focus in view.
private struct TheatreShelfRow: View {
    let shelf: TheatreShelf
    let tileSide: CGFloat
    let artworkNamespace: Namespace.ID

    @Environment(TheatreModel.self) private var model

    private var focusedIndex: Int? {
        if case .tile(shelf.id, let index) = model.focus { index } else { nil }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: Theatre.shelfTitleSpacing - Theatre.shelfFocusRoom) {
            Text(shelf.title)
                .font(Typography.theatreShelfTitle)
                .foregroundStyle(Palette.onPlayer)
                .opacity(focusedIndex != nil ? Opacity.opaque : Opacity.secondaryOnMedia)
                .padding(.horizontal, Theatre.edgeMargin)
                .animation(Theatre.focusSpring, value: focusedIndex != nil)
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
                                    focusID: .tile(shelf: shelf.id, index: index),
                                    side: tileSide,
                                    artworkNamespace: artworkNamespace
                                )
                                .id(index)
                            }
                        }
                    }
                    .padding(.vertical, Theatre.shelfFocusRoom)
                }
                .contentMargins(.horizontal, Theatre.edgeMargin, for: .scrollContent)
                .scrollIndicators(.hidden)
                .scrollClipDisabled()
                .onChange(of: focusedIndex) { _, index in
                    guard let index, model.focusMovedByKeyboard else { return }
                    withAnimation(Theatre.focusSpring) {
                        proxy.scrollTo(index, anchor: .center)
                    }
                }
            }
        }
    }
}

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
