#if os(macOS)
import SwiftData
import SwiftUI

// MARK: - Playlist

/// A playlist's songs, with Play, Shuffle and its More menu (Rename, Delete).
struct TheatrePlaylistPage: View {
    let playlist: Playlist
    let size: CGSize

    @Environment(LibraryStore.self) private var library
    @Environment(ServiceHub.self) private var hub
    @Environment(PlayerController.self) private var player
    @Environment(TheatreModel.self) private var model
    @State private var entries: LoadState<[PlaylistEntry]> = .idle

    private var current: Playlist { library.current(playlist) }
    private var tracks: [Track] { entries.value?.map(\.track) ?? [] }

    var body: some View {
        TheatreListPage(
            key: .page(.playlist(playlist)),
            size: size,
            header: TheatreListHeader(
                eyebrow: "Playlist",
                title: current.title,
                subtitle: String(localized: "\(current.itemCount) songs"),
                artworkURL: current.largeArtworkURL ?? current.artworkURL
            ),
            buttons: [TheatreButton].playShuffle("playlist", isEnabled: !tracks.isEmpty) { shuffled in
                player.play(shuffled ? tracks.shuffled() : tracks)
            } + [
                TheatreButton(id: "playlist.more", title: "More", systemImage: "ellipsis", menu: .playlist(current)) { _ in
                    model.activate(.action("playlist.more"), .more)
                },
            ],
            songs: entries.map { entries in
                entries.enumerated().map { index, entry in
                    TheatreSong(
                        id: entry.id,
                        track: entry.track,
                        detail: entry.track.duration.map(TimeFormatting.string(from:)),
                        menu: .track(entry.track, removal: removal(for: entry))
                    ) { kind in
                        let tracks = entries.map(\.track)
                        if kind == .alternate {
                            player.play(tracks.shuffled())
                        } else {
                            player.play(tracks, startingAt: index)
                        }
                    }
                }
            },
            empty: .empty(title: "No Songs Yet", systemImage: "music.note.list", message: "Add songs from any song's More menu.")
        )
        .task(id: current.itemCount) { await load() }
    }

    private func load() async {
        if let error = await refreshContent($entries, operation: { try await library.entries(in: playlist) }), entries.value != nil {
            model.error = error
        }
    }

    private func removal(for entry: PlaylistEntry) -> TrackRemoval? {
        guard hub.catalog.capabilities.contains(.removeFromPlaylists) else { return nil }
        return TrackRemoval(title: "Remove from Playlist") { Task { await remove(entry) } }
    }

    /// Removes at once and puts the song back if the service refuses.
    private func remove(_ entry: PlaylistEntry) async {
        guard case .loaded(var items) = entries, let index = items.firstIndex(of: entry) else { return }
        items.remove(at: index)
        entries = .loaded(items)
        do {
            try await library.remove(entry, from: playlist)
        } catch {
            if case .loaded(var current) = entries {
                current.insert(entry, at: min(index, current.count))
                entries = .loaded(current)
            }
            model.error = AppError(error)
        }
    }
}

// MARK: - Recently Played

/// Theatre Mode's Recently Played: the songs played on the selected service, newest first.
struct TheatreRecentsView: View {
    let size: CGSize

    @Environment(ServiceHub.self) private var hub

    var body: some View {
        TheatreRecentPlays(service: hub.current, size: size)
            .id(hub.current)
    }
}

private struct TheatreRecentPlays: View {
    let service: MusicService
    let size: CGSize

    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @Environment(TheatreModel.self) private var model
    @Environment(TheatreMenuContext.self) private var menus
    @Environment(\.modelContext) private var modelContext
    @Query private var recentPlays: [RecentPlay]

    init(service: MusicService, size: CGSize) {
        self.service = service
        self.size = size
        let source = service.rawValue
        _recentPlays = Query(
            filter: #Predicate<RecentPlay> { $0.source == source },
            sort: \.lastPlayedAt,
            order: .reverse
        )
    }

    var body: some View {
        let tracks = recentPlays.map(\.track)
        TheatreListPage(
            key: .section(.recents),
            size: size,
            header: TheatreListHeader(
                eyebrow: "Library",
                title: String(localized: "Recently Played"),
                subtitle: String(localized: "On \(service.name)"),
                artworkURL: recentPlays.first.flatMap { $0.largeArtworkURL ?? $0.artworkURL },
                symbol: "clock.arrow.circlepath"
            ),
            buttons: recentPlays.isEmpty ? [
                TheatreButton(id: "recents.home", title: "Browse Home", systemImage: "house", isProminent: true) { _ in
                    router.theatreScreen = .home
                },
            ] : [TheatreButton].playShuffle("recents", isEnabled: true) { shuffled in
                player.play(shuffled ? tracks.shuffled() : tracks)
            } + [
                TheatreButton(id: "recents.clear", title: "Clear", systemImage: "trash") { _ in
                    confirmClear()
                },
            ],
            songs: .loaded(recentPlays.enumerated().map { index, play in
                TheatreSong(
                    id: play.videoID,
                    track: play.track,
                    detail: play.lastPlayedAt.formatted(.relative(presentation: .named)),
                    menu: .track(play.track, removal: TrackRemoval(title: "Remove from Recently Played") { remove(play) })
                ) { _ in
                    player.play(tracks, startingAt: index)
                }
            }),
            empty: .empty(
                title: "Nothing Played Yet",
                systemImage: "clock.arrow.circlepath",
                message: "Songs you play on \(service.name) show up here so you can jump back in."
            )
        )
    }

    private func confirmClear() {
        model.present(menus.confirm(
            String(localized: "Clear \(service.name) history?"),
            message: String(localized: "This removes songs you played on \(service.name) from this device. Your playlists aren't affected."),
            action: "Clear History",
            perform: clearHistory
        ))
    }

    private func remove(_ play: RecentPlay) {
        modelContext.delete(play)
        save()
    }

    private func clearHistory() {
        let source = service.rawValue
        do {
            try modelContext.delete(model: RecentPlay.self, where: #Predicate { $0.source == source })
            save()
        } catch {
            model.error = AppError(error)
        }
    }

    private func save() {
        do {
            try modelContext.save()
        } catch {
            model.error = AppError(error)
        }
    }
}

// MARK: - Songs from Home and Discover

/// The whole trending chart, from Trending Now's See All.
struct TheatreChartPage: View {
    let size: CGSize

    @Environment(HomeFeed.self) private var feed
    @Environment(ServiceHub.self) private var hub
    @Environment(PlayerController.self) private var player

    var body: some View {
        let tracks = feed.trending.value ?? []
        TheatreListPage(
            key: .page(.chart),
            size: size,
            header: TheatreListHeader(
                eyebrow: "Trending Now",
                title: String(localized: "Top Songs"),
                subtitle: hub.catalog.chartDescription,
                artworkURL: tracks.first.flatMap { $0.largeArtworkURL ?? $0.artworkURL },
                symbol: "chart.line.uptrend.xyaxis"
            ),
            buttons: [TheatreButton].playShuffle("chart", isEnabled: !tracks.isEmpty) { shuffled in
                player.play(shuffled ? tracks.shuffled() : tracks)
            },
            songs: feed.trending.map { tracks in
                tracks.enumerated().map { index, track in
                    TheatreSong(
                        id: "\(index).\(track.id)",
                        track: track,
                        leading: .rank(index + 1),
                        detail: track.duration.map(TimeFormatting.string(from:)),
                        menu: .track(track)
                    ) { _ in
                        player.play(tracks, startingAt: index)
                    }
                }
            },
            empty: .empty(title: "No Chart Here", systemImage: "chart.line.uptrend.xyaxis", message: "There's no chart for your region.")
        )
        .task { await feed.loadTrending(force: false) }
    }
}

/// Every song recently added to the user's playlists, from Recently Added's See All.
struct TheatreRecentlyAddedPage: View {
    let size: CGSize

    @Environment(HomeFeed.self) private var feed
    @Environment(PlayerController.self) private var player

    var body: some View {
        let tracks = feed.recentlyAdded.value?.map(\.track) ?? []
        TheatreListPage(
            key: .page(.recentlyAdded),
            size: size,
            header: TheatreListHeader(
                eyebrow: "Your Playlists",
                title: String(localized: "Recently Added"),
                artworkURL: tracks.first.flatMap { $0.largeArtworkURL ?? $0.artworkURL },
                symbol: "plus.circle"
            ),
            buttons: [TheatreButton].playShuffle("recentlyAdded", isEnabled: !tracks.isEmpty) { shuffled in
                player.play(shuffled ? tracks.shuffled() : tracks)
            },
            songs: feed.recentlyAdded.map { entries in
                entries.enumerated().map { index, entry in
                    TheatreSong(
                        id: "\(index).\(entry.id)",
                        track: entry.track,
                        detail: entry.addedAt.formatted(.relative(presentation: .named)),
                        menu: .track(entry.track)
                    ) { _ in
                        player.play(entries.map(\.track), startingAt: index)
                    }
                }
            },
            empty: .empty(title: "Nothing Added Lately", systemImage: "plus.circle", message: "Songs you add to your playlists show up here.")
        )
    }
}

/// A genre's best-selling songs from Apple's charts, played on the selected service.
struct TheatreGenrePage: View {
    let genre: MusicGenre
    let size: CGSize

    @Environment(CatalogBrowser.self) private var catalog
    @Environment(ServiceHub.self) private var hub
    @Environment(PlayerController.self) private var player
    @State private var songs: LoadState<[Track]> = .idle

    private var tint: Color {
        let index = MusicGenre.all.firstIndex(of: genre) ?? 0
        return Palette.genreTints[index % Palette.genreTints.count]
    }

    var body: some View {
        let tracks = CatalogPlayback.tracks(songs.value ?? [], on: hub.current)
        TheatreListPage(
            key: .page(.genre(genre)),
            size: size,
            header: TheatreListHeader(
                eyebrow: "Top Songs",
                title: genre.name,
                symbol: genre.systemImage,
                tint: tint
            ),
            buttons: [TheatreButton].playShuffle("genre", isEnabled: !tracks.isEmpty) { shuffled in
                player.play(shuffled ? tracks.shuffled() : tracks)
            },
            songs: songs.map { _ in
                tracks.enumerated().map { index, track in
                    TheatreSong(
                        id: "\(index).\(track.id)",
                        track: track,
                        leading: .rank(index + 1),
                        menu: .track(track)
                    ) { _ in
                        player.play(tracks, startingAt: index)
                    }
                }
            },
            empty: .empty(
                title: "No Songs Here Yet",
                systemImage: genre.systemImage,
                message: "Apple has no \(genre.name) chart for your region. Try another genre."
            ),
            loadingMessage: "Finding \(genre.name) songs…"
        )
        .task {
            if songs.value == nil {
                await refreshContent($songs) { try await catalog.topSongs(in: genre) }
            }
        }
    }
}

// MARK: - Search

/// Theatre Mode's Search: a big field over the results, which follow the typing as on Search.
/// ↓ or Return moves from the field into the results.
struct TheatreSearchView: View {
    let size: CGSize
    let keyFocus: FocusState<TheatreKeyFocus?>.Binding

    @Environment(ServiceHub.self) private var hub
    @Environment(PlayerController.self) private var player
    @Environment(SearchSession.self) private var session
    @Environment(TheatreModel.self) private var model
    @State private var submitCount = 0
    @State private var handledSubmitCount = 0

    private var trimmedQuery: String {
        session.query.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var isFieldFocused: Bool { model.focus == .action(TheatreActionID.searchField) }

    var body: some View {
        TheatreListPage(
            key: .section(.search),
            size: size,
            header: TheatreListHeader(
                eyebrow: LocalizedStringKey(hub.current.name),
                title: String(localized: "Search"),
                subtitle: session.isSearching ? String(localized: "Searching…") : ""
            ),
            accessoryFocus: [.action(TheatreActionID.searchField)],
            songs: songs,
            empty: emptyStatus,
            loadingMessage: "Searching…"
        ) {
            field
        }
        .task(id: "\(trimmedQuery)|\(hub.current.rawValue)|\(submitCount)") {
            let isSubmit = submitCount != handledSubmitCount
            handledSubmitCount = submitCount
            await session.search(trimmedQuery, in: hub, waitsForPause: !isSubmit)
        }
    }

    private var songs: LoadState<[TheatreSong]> {
        if case .idle = session.results { return .loaded([]) }
        return session.results.map { tracks in
            tracks.enumerated().map { index, track in
                TheatreSong(
                    id: "\(index).\(track.id)",
                    track: track,
                    detail: track.duration.map(TimeFormatting.string(from:)),
                    menu: .track(track)
                ) { _ in
                    // Results aren't a list to play through, so only the chosen song plays.
                    player.play([track])
                }
            }
        }
    }

    private var emptyStatus: TheatreStatusView.Status {
        if case .loaded = session.results, !session.resultsQuery.isEmpty {
            return .empty(title: "No Results", systemImage: "magnifyingglass", message: "Check the spelling or try a new search.")
        }
        return .empty(
            title: LocalizedStringKey(String(localized: "Search \(hub.current.name)")),
            systemImage: "magnifyingglass",
            message: "Find songs and artists. Results appear as you type."
        )
    }

    private var field: some View {
        @Bindable var session = session
        return HStack(spacing: Spacing.medium) {
            Image(systemName: "magnifyingglass")
                .font(Typography.theatreControl)
            TextField("Songs, artists, music videos", text: $session.query)
                .textFieldStyle(.plain)
                .font(Typography.theatreTileTitle)
                .focused(keyFocus, equals: .searchField)
                .onSubmit {
                    submitCount += 1
                    _ = model.move(.down)
                }
                .onKeyPress(.downArrow) {
                    _ = model.move(.down)
                    return .handled
                }
                .onKeyPress(.upArrow) {
                    _ = model.move(.up)
                    return .handled
                }
                .onKeyPress(.escape) {
                    if session.query.isEmpty {
                        model.setFocus(.screen(.search))
                    } else {
                        session.query = ""
                    }
                    return .handled
                }
            if !session.query.isEmpty {
                Button {
                    session.query = ""
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(Typography.theatreControl)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Clear")
            }
        }
        .foregroundStyle(Palette.onPlayer)
        .padding(.horizontal, Spacing.large)
        .padding(.vertical, Spacing.medium)
        .glassEffect(.regular.interactive(), in: .capsule)
        .overlay {
            Capsule()
                .strokeBorder(Palette.brand, lineWidth: Theatre.focusRingWidth)
                .opacity(isFieldFocused ? Opacity.opaque : Opacity.hidden)
        }
        .shadow(color: Palette.brand.opacity(isFieldFocused ? Theatre.glowOpacity / 2 : 0), radius: Theatre.focusGlowRadius)
        .animation(Theatre.focusSpring, value: isFieldFocused)
        .onTapGesture { model.setFocus(.action(TheatreActionID.searchField), byKeyboard: false) }
    }
}

// MARK: - Album

/// An album from Apple's catalog, found from one of its songs or picked on an artist's page.
struct TheatreAlbumPage: View {
    let track: Track
    var albumID: String?
    let size: CGSize

    @Environment(CatalogBrowser.self) private var catalog
    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @State private var album: LoadState<Album?> = .idle

    private var page: TheatrePage {
        .catalog(albumID.map { .catalogAlbum(id: $0, openedFrom: track) } ?? .album(track))
    }

    var body: some View {
        let loaded = album.value ?? nil
        let tracks = loaded.map { CatalogPlayback.tracks($0.tracks, openedFrom: track) } ?? []
        TheatreListPage(
            key: .page(page),
            size: size,
            header: header(loaded),
            buttons: [TheatreButton].playShuffle("album", isEnabled: !tracks.isEmpty) { shuffled in
                player.play(shuffled ? tracks.shuffled() : tracks)
            } + (loaded.map { album in
                [TheatreButton(id: "album.artist", title: "Go to Artist", systemImage: "music.mic") { _ in
                    // A compilation's artist ("Various Artists") isn't in the catalog, so this
                    // goes to the artist of a song credited to the album's artist.
                    router.showArtist(for: album.tracks.first { $0.artist == album.artist } ?? track)
                }]
            } ?? []),
            songs: album.map { album in
                tracks.enumerated().map { index, song in
                    TheatreSong(
                        id: "\(index).\(song.id)",
                        track: song,
                        leading: .number(index + 1),
                        detail: song.duration.map(TimeFormatting.string(from:)),
                        showsArtist: song.artist != album?.artist,
                        menu: .track(song, showsAlbum: false)
                    ) { _ in
                        player.play(tracks, startingAt: index)
                    }
                }
            },
            empty: .empty(title: "No Album Found", systemImage: "square.stack", message: "Apple's music catalog doesn't list an album for this song."),
            loadingMessage: "Finding the album…"
        )
        .task {
            guard album.value == nil else { return }
            await refreshContent($album) {
                if let albumID {
                    try await catalog.album(id: albumID)
                } else {
                    try await catalog.album(containing: track)
                }
            }
        }
    }

    private func header(_ album: Album?) -> TheatreListHeader {
        guard let album else {
            return TheatreListHeader(eyebrow: "Album", title: track.albumTitle ?? track.title, subtitle: track.artist, artworkURL: track.largeArtworkURL ?? track.artworkURL, symbol: "square.stack")
        }
        var details = [album.artist]
        if let year = album.releaseYear { details.append(String(year)) }
        details.append(String(localized: "\(album.tracks.count) songs"))
        return TheatreListHeader(
            eyebrow: "Album",
            title: album.title,
            subtitle: details.joined(separator: " · "),
            artworkURL: album.largeArtworkURL ?? album.artworkURL,
            symbol: "square.stack"
        )
    }
}

// MARK: - Artist

/// An artist from Apple's catalog: their top songs, then their albums, singles and EPs, and
/// releases they appear on, as shelves.
struct TheatreArtistPage: View {
    let track: Track
    let size: CGSize
    let artworkNamespace: Namespace.ID

    @Environment(CatalogBrowser.self) private var catalog
    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @Environment(TheatreModel.self) private var model
    @State private var artist: LoadState<Artist?> = .idle

    private var key: TheatrePageKey { .page(.catalog(.artist(track))) }

    var body: some View {
        let loaded = artist.value ?? nil
        TheatreShelvesPage(
            key: key,
            size: size,
            artworkNamespace: artworkNamespace,
            hero: TheatreHeroContent(
                eyebrow: "Artist",
                title: loaded?.name ?? track.artist,
                subtitle: loaded?.genre ?? "",
                artworkURL: loaded?.tracks.first.flatMap { $0.largeArtworkURL ?? $0.artworkURL } ?? track.largeArtworkURL
            ),
            buttons: loaded.map(buttons) ?? [],
            shelves: loaded.map(shelves) ?? [],
            status: status
        )
        .task {
            guard artist.value == nil else { return }
            await refreshContent($artist) { try await catalog.artist(of: track) }
        }
    }

    private var status: TheatreStatusView.Status? {
        switch artist {
        case .idle, .loading: .loading("Finding the artist…")
        case .failed(let error): .failed(error)
        case .loaded(nil): .empty(title: "No Artist Found", systemImage: "music.mic", message: "Apple's music catalog doesn't list this artist.")
        case .loaded: nil
        }
    }

    private func playable(_ artist: Artist) -> [Track] {
        CatalogPlayback.tracks(artist.tracks, openedFrom: track)
    }

    private func buttons(_ artist: Artist) -> [TheatreButton] {
        let tracks = playable(artist)
        return [TheatreButton].playShuffle("artist", isEnabled: !tracks.isEmpty) { shuffled in
            player.play(shuffled ? tracks.shuffled() : tracks)
        }
    }

    private func shelves(_ artist: Artist) -> [TheatreShelf] {
        var shelves: [TheatreShelf] = []
        let tracks = playable(artist)
        if !tracks.isEmpty {
            shelves.append(TheatreShelf.from(.loaded(tracks), id: "artist.top", title: "Top Songs", retry: {}) { tracks, index in
                var item = TheatreItem.track(tracks, at: index, id: "artist.top", player: player) {
                    model.launchTile = .item(row: "artist.top", index: index)
                    router.theatreScreen = .stage
                }
                item.menu = .track(tracks[index], showsArtist: false)
                return item
            })
            if tracks.count > Theatre.shelfLimit, let top = shelves.last {
                let seeAll = TheatreItem.seeAll(id: "artist.top.all", subtitle: String(localized: "\(tracks.count) songs")) {
                    router.showTheatrePage(.artistSongs(artist, openedFrom: track))
                }
                shelves[shelves.count - 1] = TheatreShelf(id: top.id, title: top.title, content: .items(top.items + [seeAll]))
            }
        }
        shelves.append(releaseShelf("artist.albums", "Albums", artist.albums))
        shelves.append(releaseShelf("artist.singles", "Singles & EPs", artist.singles))
        shelves.append(releaseShelf("artist.appearsOn", "Appears On", artist.appearsOn))
        return shelves.filter { !$0.items.isEmpty }
    }

    private func releaseShelf(_ id: String, _ title: LocalizedStringKey, _ releases: [AlbumSummary]) -> TheatreShelf {
        let items = releases.map { release in
            TheatreItem(
                id: "\(id).\(release.id)",
                title: release.title,
                subtitle: release.releaseYear.map(String.init) ?? "",
                artworkURL: release.largeArtworkURL ?? release.artworkURL,
                symbol: "square.stack",
                hints: [.open]
            ) { _ in
                router.showAlbum(id: release.id, openedFrom: track)
            }
        }
        return TheatreShelf(id: id, title: title, content: .items(items))
    }
}
/// All of an artist's songs, most popular first, from Top Songs' See All.
struct TheatreArtistSongsPage: View {
    let artist: Artist
    let openedFrom: Track
    let size: CGSize

    @Environment(PlayerController.self) private var player

    var body: some View {
        let tracks = CatalogPlayback.tracks(artist.tracks, openedFrom: openedFrom)
        TheatreListPage(
            key: .page(.artistSongs(artist, openedFrom: openedFrom)),
            size: size,
            header: TheatreListHeader(
                eyebrow: "Top Songs",
                title: artist.name,
                subtitle: String(localized: "\(tracks.count) songs"),
                artworkURL: tracks.first.flatMap { $0.largeArtworkURL ?? $0.artworkURL },
                symbol: "music.mic"
            ),
            buttons: [TheatreButton].playShuffle("artistSongs", isEnabled: !tracks.isEmpty) { shuffled in
                player.play(shuffled ? tracks.shuffled() : tracks)
            },
            songs: .loaded(tracks.enumerated().map { index, song in
                TheatreSong(
                    id: "\(index).\(song.id)",
                    track: song,
                    detail: song.albumAndYear,
                    menu: .track(song, showsArtist: false)
                ) { _ in
                    player.play(tracks, startingAt: index)
                }
            }),
            empty: .empty(title: "No Songs", systemImage: "music.mic", message: "Apple's catalog lists no songs for this artist.")
        )
    }
}
#endif
