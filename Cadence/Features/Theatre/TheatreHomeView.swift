#if os(macOS)
import AuthenticationServices
import SwiftData
import SwiftUI

/// Theatre Mode's Home: the same shelves as Home, as big tiles. Personal shelves when the
/// service is connected, Trending either way; shelves the service doesn't support are left out.
/// Signed out, the hero offers to connect.
struct TheatreHomeView: View {
    let size: CGSize
    let artworkNamespace: Namespace.ID

    @Environment(TheatreModel.self) private var model
    @Environment(TheatreMenuContext.self) private var menus
    @Environment(HomeFeed.self) private var feed
    @Environment(ServiceHub.self) private var hub
    @Environment(LibraryStore.self) private var library
    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @Environment(\.webAuthenticationSession) private var webAuthenticationSession
    @Query(sort: \RecentPlay.lastPlayedAt, order: .reverse) private var recentPlays: [RecentPlay]
    @State private var isConnecting = false

    private var recentTracks: [Track] { feed.recentTracks(from: recentPlays) }

    var body: some View {
        let feature = feed.hero(recentTracks: recentTracks)
        TheatreShelvesPage(
            key: .section(.home),
            size: size,
            artworkNamespace: artworkNamespace,
            hero: hero(feature),
            buttons: buttons(feature),
            shelves: shelves
        )
        .task(id: hub.connectionKey) {
            await feed.load(force: false)
            if hub.catalog.isConnected, library.playlists.value == nil {
                await library.loadPlaylists()
            }
        }
        .task { await feed.loadTrending(force: false) }
        .onChange(of: feed.refreshError) { _, error in
            // Shown in Theatre Mode's own alert, and cleared so the next one shows too.
            guard let error else { return }
            model.error = error
            feed.refreshError = nil
        }
    }

    // MARK: Hero

    private func hero(_ feature: HomeFeed.Feature?) -> TheatreHeroContent {
        if let feature, let track = feature.tracks.first {
            return TheatreHeroContent(
                eyebrow: feature.eyebrow,
                title: track.title,
                subtitle: track.artist,
                artworkURL: track.largeArtworkURL ?? track.artworkURL
            )
        }
        return TheatreHeroContent(
            eyebrow: feed.firstName.map { "Welcome, \($0)" } ?? "Theatre",
            title: String(localized: "Cadence"),
            subtitle: hub.catalog.isConnected ? "" : hub.catalog.connectPrompt
        )
    }

    private func buttons(_ feature: HomeFeed.Feature?) -> [TheatreButton] {
        var buttons: [TheatreButton] = []
        if let feature, !feature.tracks.isEmpty {
            buttons.append(TheatreButton(id: "home.play", title: "Play", systemImage: "play.fill", isProminent: true, menu: .track(feature.tracks[0])) { kind in
                player.play(kind == .alternate ? feature.tracks.shuffled() : feature.tracks)
                router.theatreScreen = .stage
            })
        }
        if !hub.catalog.isConnected {
            buttons.append(TheatreButton(
                id: "home.connect",
                title: LocalizedStringKey(hub.catalog.connectTitle),
                systemImage: hub.catalog.service.systemImage,
                isProminent: buttons.isEmpty,
                isEnabled: hub.catalog.isConfigured && !isConnecting
            ) { _ in connect() })
        }
        return buttons
    }

    private func connect() {
        isConnecting = true
        Task {
            defer { isConnecting = false }
            do {
                try await hub.catalog.connect(using: webAuthenticationSession)
            } catch AppError.signInCancelled {
                // The user closed the sheet; nothing to report.
            } catch {
                model.error = AppError(error)
            }
        }
    }

    // MARK: Shelves

    private var shelves: [TheatreShelf] {
        var shelves: [TheatreShelf] = []
        if !recentTracks.isEmpty {
            shelves.append(trackShelf("recents", "Continue Listening", .loaded(recentTracks)))
        }
        if hub.catalog.isConnected {
            shelves.append(playlistShelf)
            if feed.supports(.likedSongs) {
                shelves.append(trackShelf("liked", "Liked Music", feed.liked) { await feed.loadLiked(force: true) })
            }
            let onRepeat = feed.onRepeatTracks(from: recentPlays)
            if !onRepeat.isEmpty {
                shelves.append(trackShelf("onRepeat", "On Repeat", .loaded(onRepeat)))
            }
            if feed.supports(.recentlyAdded) {
                shelves.append(trackShelf(
                    "recentlyAdded",
                    "Recently Added",
                    feed.recentlyAdded.map { $0.map(\.track) },
                    seeAll: .recentlyAdded
                ) { await feed.loadRecentlyAdded(force: true) })
            }
            if feed.supports(.newFromSubscriptions) {
                shelves.append(trackShelf("subscriptions", "New From Your Subscriptions", feed.subscriptionUploads) {
                    await feed.loadSubscriptionUploads(force: true)
                })
            }
        }
        if showsTrending {
            shelves.append(trackShelf("trending", "Trending Now", feed.trending, subtitle: hub.catalog.chartDescription, seeAll: .chart) {
                await feed.loadTrending(force: true)
            })
        }
        // Empty shelves have nothing to show.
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

    private func trackShelf(
        _ id: String,
        _ title: LocalizedStringKey,
        _ state: LoadState<[Track]>,
        subtitle: String? = nil,
        seeAll page: TheatrePage? = nil,
        retry: @escaping () async -> Void = {}
    ) -> TheatreShelf {
        let shelf = TheatreShelf.from(state, id: id, title: title, subtitle: subtitle, retry: retry) { tracks, index in
            TheatreItem.track(tracks, at: index, id: id, player: player) {
                launchStage(from: .item(row: id, index: index))
            }
        }
        // A shelf showing only part of what there is ends in a way to see all of it.
        guard let page, let count = state.value?.count, count > Theatre.shelfLimit else { return shelf }
        let seeAll = TheatreItem.seeAll(id: "\(id).all", subtitle: String(localized: "\(count) songs")) {
            router.showTheatrePage(page)
        }
        return TheatreShelf(id: id, title: title, subtitle: subtitle, content: .items(shelf.items + [seeAll]))
    }

    private var playlistShelf: TheatreShelf {
        let shelf = TheatreShelf.from(library.playlists, id: "playlists", title: "Your Playlists", retry: library.loadPlaylists) { playlists, index in
            TheatreItem.playlist(playlists[index], menus: menus, router: router)
        }
        guard let count = library.playlists.value?.count, count > Theatre.shelfLimit else { return shelf }
        let seeAll = TheatreItem.seeAll(id: "playlists.all", subtitle: String(localized: "\(count) playlists")) {
            router.theatreScreen = .playlists
        }
        return TheatreShelf(id: shelf.id, title: shelf.title, content: .items(shelf.items + [seeAll]))
    }

    private func launchStage(from tile: TheatreFocusID) {
        model.launchTile = tile
        router.theatreScreen = .stage
    }
}

extension TheatreItem {
    /// A playlist: Return opens it, ⇧Return shuffles it.
    static func playlist(_ playlist: Playlist, menus: TheatreMenuContext, router: AppRouter) -> TheatreItem {
        TheatreItem(
            id: "playlist.\(playlist.id)",
            title: playlist.title,
            subtitle: String(localized: "\(playlist.itemCount) songs"),
            artworkURL: playlist.largeArtworkURL ?? playlist.artworkURL,
            symbol: "music.note.list",
            hints: [.open, .shuffle, .more],
            menu: .playlist(playlist)
        ) { kind in
            if kind == .alternate {
                menus.play(playlist, shuffled: true)
            } else {
                router.showTheatrePage(.playlist(playlist))
            }
        }
    }
}

// MARK: - Discover

/// Theatre Mode's Discover: what's trending on the service, then every genre to explore.
struct TheatreDiscoverView: View {
    let size: CGSize
    let artworkNamespace: Namespace.ID

    @Environment(HomeFeed.self) private var feed
    @Environment(ServiceHub.self) private var hub
    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @Environment(TheatreModel.self) private var model

    var body: some View {
        TheatreShelvesPage(
            key: .section(.discover),
            size: size,
            artworkNamespace: artworkNamespace,
            hero: TheatreHeroContent(
                eyebrow: "Discover",
                title: String(localized: "Browse"),
                subtitle: hub.catalog.chartDescription,
                artworkURL: feed.trending.value?.first?.largeArtworkURL
            ),
            buttons: buttons,
            shelves: shelves
        )
        .task(id: hub.current) { await feed.loadTrending(force: false) }
    }

    private var buttons: [TheatreButton] {
        guard let chart = feed.trending.value, !chart.isEmpty else { return [] }
        return [
            TheatreButton(id: "discover.chart", title: "Top Songs", systemImage: "chart.line.uptrend.xyaxis", isProminent: true) { _ in
                router.showTheatrePage(.chart)
            },
            TheatreButton(id: "discover.shuffle", title: "Shuffle the Chart", systemImage: "shuffle") { _ in
                player.play(chart.shuffled())
                router.theatreScreen = .stage
            },
        ]
    }

    private var shelves: [TheatreShelf] {
        var shelves: [TheatreShelf] = []
        // Some regions have no chart; the genres still work.
        if feed.trending.value?.isEmpty != true {
            shelves.append(TheatreShelf.from(
                feed.trending,
                id: "chart",
                title: "Trending Now",
                retry: { await feed.loadTrending(force: true) }
            ) { tracks, index in
                TheatreItem.track(tracks, at: index, id: "chart", player: player, badge: "\(index + 1)") {
                    model.launchTile = .item(row: "chart", index: index)
                    router.theatreScreen = .stage
                }
            })
        }
        let genres = MusicGenre.all.enumerated().map { index, genre in
            TheatreItem(
                id: "genre.\(genre.id)",
                title: genre.name,
                subtitle: String(localized: "Top Songs"),
                symbol: genre.systemImage,
                tint: Palette.genreTints[index % Palette.genreTints.count],
                hints: [.open]
            ) { _ in
                router.showTheatrePage(.genre(genre))
            }
        }
        shelves.append(TheatreShelf(id: "genres", title: "Browse by Genre", content: .items(genres)))
        return shelves
    }
}

// MARK: - Playlists

/// Theatre Mode's Playlists: every playlist as a big tile in a grid, after a New Playlist tile.
struct TheatrePlaylistsView: View {
    let size: CGSize
    let artworkNamespace: Namespace.ID

    @Environment(ServiceHub.self) private var hub
    @Environment(LibraryStore.self) private var library
    @Environment(AppRouter.self) private var router
    @Environment(TheatreModel.self) private var model
    @Environment(TheatreMenuContext.self) private var menus

    var body: some View {
        TheatreShelvesPage(
            key: .section(.playlists),
            size: size,
            artworkNamespace: artworkNamespace,
            hero: TheatreHeroContent(
                eyebrow: "Library",
                title: String(localized: "Playlists"),
                subtitle: subtitle,
                artworkURL: library.playlists.value?.first.flatMap { $0.largeArtworkURL ?? $0.artworkURL }
            ),
            shelves: shelves,
            wrapsShelves: true,
            status: status
        )
        .task(id: hub.connectionKey) {
            if hub.catalog.isConnected {
                await library.loadPlaylists()
            } else {
                library.reset()
            }
        }
    }

    private var canCreate: Bool {
        hub.catalog.isConnected && hub.catalog.capabilities.contains(.createPlaylists)
    }

    private var subtitle: String {
        guard let playlists = library.playlists.value else { return "" }
        return String(localized: "\(playlists.count) playlists")
    }

    private var shelves: [TheatreShelf] {
        guard hub.catalog.isConnected, case .loaded(let playlists) = library.playlists else { return [] }
        var items = playlists.map { TheatreItem.playlist($0, menus: menus, router: router) }
        if canCreate {
            items.insert(TheatreItem(
                id: "playlists.new",
                title: String(localized: "New Playlist"),
                subtitle: String(localized: "Create"),
                symbol: "plus",
                tint: Palette.brand,
                hints: [TheatreHint(key: "↩", label: "Create")]
            ) { _ in
                model.isCreatingPlaylist = true
            }, at: 0)
        }
        guard !items.isEmpty else { return [] }
        return [TheatreShelf(id: "playlists", title: "Your Playlists", content: .items(items))]
    }

    private var status: TheatreStatusView.Status? {
        if !hub.catalog.isConfigured || !hub.catalog.isConnected {
            return .empty(title: "Connect to See Playlists", systemImage: "music.note.list", message: LocalizedStringKey(hub.catalog.connectPrompt))
        }
        switch library.playlists {
        case .idle, .loading: return .loading("Loading playlists…")
        case .failed(let error): return .failed(error)
        case .loaded: return .empty(title: "No Playlists Yet", systemImage: "music.note.list", message: "Playlists you make show up here.")
        }
    }
}
#endif
