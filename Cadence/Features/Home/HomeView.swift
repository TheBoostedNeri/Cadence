import SwiftData
import SwiftUI

/// Home, laid out like an artist's page: a full-bleed hero with the song to play next, whose
/// artwork melts into a blurred copy of itself, then shelves of songs in swipeable columns,
/// carousels and frosted tiles. Personal shelves when the active service is connected; a
/// connect prompt and Trending otherwise. Shelves the service doesn't support are left out.
/// Each shelf loads and fails on its own, so one problem never blanks the whole screen.
struct HomeView: View {
    @Environment(ServiceHub.self) private var hub
    @Environment(LibraryStore.self) private var library
    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @Environment(\.isWideLayout) private var isWideLayout
    /// Every service's plays; the store keeps only the latest few, so filtering here is cheap.
    @Query(sort: \RecentPlay.lastPlayedAt, order: .reverse) private var recentPlays: [RecentPlay]
    @State private var liked: LoadState<[Track]> = .idle
    @State private var subscriptionUploads: LoadState<[Track]> = .idle
    @State private var recentlyAdded: LoadState<[AddedTrack]> = .idle
    @State private var isShowingAllRecentlyAdded = false
    @State private var trending: LoadState<[Track]> = .idle
    @State private var firstName: String?
    /// The service the shelves were loaded from; switching services clears them.
    @State private var loadedService: MusicService?
    @State private var refreshError: AppError?
    @State private var pageSize: CGSize = .zero
    /// "Home" moves into the navigation bar once the hero scrolls away, like an artist's name.
    @State private var isPastHero = false
    /// The page's sheet has covered the whole hero. The Mac draws the artwork behind the scroll
    /// view, where it would otherwise keep tinting the toolbar over the shelves.
    @State private var isHeroCovered = false
    @State private var isRefreshing = false
    /// Set once a pull starts a refresh, and cleared when the page settles back, so one pull
    /// refreshes once however long it's held.
    @State private var isPullSpent = false
    /// Bumped as a pull starts a refresh, for its haptic.
    @State private var pullRefreshes = 0

    var body: some View {
        TabNavigationStack(.home) {
            ScrollView {
                if showsHero {
                    VStack(alignment: .leading, spacing: Spacing.none) {
                        HomeHero(
                            greeting: greeting,
                            eyebrow: hero?.eyebrow,
                            track: hero?.tracks.first,
                            height: heroHeight
                        ) {
                            if let hero { player.play(hero.tracks) }
                        }
                        shelves
                            .padding(.top, Spacing.xLarge)
                            .heroSheet()
                    }
                } else {
                    VStack(spacing: Spacing.large) {
                        if isRefreshing {
                            ProgressView()
                                .accessibilityLabel("Refreshing")
                        }
                        shelves
                    }
                    .padding(.top, Spacing.large)
                }
            }
            // The hero runs up under the navigation bar and the status bar.
            .ignoresSafeArea(.container, edges: showsHero ? .top : [])
            .heroArtworkBehind(
                url: HomeHero.artworkURL(for: hero?.tracks.first),
                height: heroHeight,
                placeholderSymbol: HomeHero.placeholderSymbol,
                parallaxRate: Layout.heroParallaxRate,
                isShown: showsHero && !isHeroCovered
            )
            // The full height, bars included: the tab bar shrinks as the page scrolls down, and
            // measuring inside it would resize the hero mid-scroll and jump the page under it.
            .onGeometryChange(for: CGSize.self) { proxy in
                let insets = proxy.safeAreaInsets
                return CGSize(width: proxy.size.width, height: proxy.size.height + insets.top + insets.bottom)
            } action: { size in
                pageSize = size
            }
            .onScrollGeometryChange(for: Bool.self) { geometry in
                geometry.contentOffset.y > heroHeight / 2
            } action: { _, isPast in
                isPastHero = isPast
            }
            .onScrollGeometryChange(for: Bool.self) { geometry in
                geometry.contentOffset.y + geometry.contentInsets.top > heroHeight - Layout.heroSheetOverlap - Layout.heroToolbarClearance
            } action: { _, isCovered in
                isHeroCovered = isCovered
            }
            // Pull to refresh, by hand: the system's version changes the page's top inset as
            // it starts, and the hero's stretched artwork flickers as the page jumps to match.
            // Zero while scrolling normally, so this only runs during a pull.
            .onScrollGeometryChange(for: CGFloat.self) { geometry in
                max(0, -(geometry.contentOffset.y + geometry.contentInsets.top))
            } action: { _, pull in
                handlePull(pull)
            }
            .sensoryFeedback(.impact(weight: .medium), trigger: pullRefreshes)
            #if os(iOS)
            .overlay(alignment: .top) { refreshSpinner }
            #endif
            .background { Palette.backgroundGradient.ignoresSafeArea() }
            #if os(macOS)
            // No bar over the hero: the artwork runs up to the window's top edge, and the title
            // and the toolbar's background come back once the hero scrolls away.
            .navigationTitle(isOverHero ? "" : "Home")
            .toolbarBackgroundVisibility(isOverHero ? .hidden : .automatic, for: .windowToolbar)
            .scrollEdgeEffectHidden(isOverHero, for: .top)
            #else
            // Fixed, so the bar isn't rebuilt as the hero scrolls past: with the hero, the
            // principal item below draws the title and fades it in instead.
            .navigationTitle("Home")
            .navigationTitleStyle(showsHero ? .inline : .large)
            // The soft fade under the navigation bar switches on and off as the hero moves past
            // it, redrawing over the top of the artwork mid-pull. The artwork needs no fade.
            .scrollEdgeEffectHidden(showsHero, for: .top)
            #endif
            .catalogPageDestinations()
            .toolbar {
                #if os(macOS)
                // The window's toolbar shows the title already, and would draw an empty glass
                // button around a faded-out item, so the spinner is only there while it spins.
                if isRefreshing {
                    ToolbarItem(placement: .principal) {
                        ProgressView()
                            .controlSize(.small)
                            .accessibilityLabel("Refreshing")
                    }
                }
                #else
                if showsHero {
                    // The title, faded in once the hero scrolls away. Always in the bar, as
                    // adding an item mid-pull re-lays out the whole bar and flickers the top of
                    // the artwork. The refresh spinner stays out of it (see `refreshSpinner`).
                    ToolbarItem(placement: .principal) {
                        Text("Home")
                            .font(Typography.headline)
                            .opacity(isPastHero ? Opacity.opaque : Opacity.hidden)
                            .accessibilityHidden(!isPastHero)
                    }
                }
                #endif
                ToolbarItem(placement: .primaryAction) {
                    #if os(iOS)
                    Button("Settings", systemImage: "gearshape") {
                        router.isAccountPresented = true
                    }
                    // Black (white in dark mode) rather than the app color.
                    .tint(Palette.textPrimary)
                    #else
                    // The Mac opens its standard Settings window (also ⌘,).
                    SettingsLink {
                        Label("Settings", systemImage: "gearshape")
                    }
                    #endif
                }
            }
            .navigationDestination(for: Playlist.self) { playlist in
                PlaylistDetailView(playlist: playlist)
                    .pushedPage()
            }
            .navigationDestination(isPresented: $isShowingAllRecentlyAdded) {
                RecentlyAddedView(entries: recentlyAdded.value ?? [])
                    .pushedPage()
            }
            .task(id: hub.connectionKey) { await load(force: false) }
            .errorAlert($refreshError)
        }
    }

    #if os(iOS)
    /// The spinner while a pull refreshes the page, just below the navigation bar over the
    /// hero's artwork. Not in the bar: showing it there grows the bar, and the page, which runs
    /// up under it, was left a few points lower after the refresh, opening a strip above the
    /// artwork. Without the hero, it sits above the shelves instead.
    @ViewBuilder private var refreshSpinner: some View {
        if showsHero {
            ProgressView()
                .tint(Palette.onPlayer)
                .padding(.top, Spacing.small)
                .opacity(isRefreshing ? Opacity.opaque : Opacity.hidden)
                .allowsHitTesting(false)
                .accessibilityLabel("Refreshing")
                .accessibilityHidden(!isRefreshing)
        }
    }
    #endif

    /// Starts a refresh once a pull passes `Layout.pullToRefreshDistance`, once per pull.
    private func handlePull(_ pull: CGFloat) {
        if pull <= 0 {
            isPullSpent = false
        } else if pull >= Layout.pullToRefreshDistance, !isPullSpent, !isRefreshing {
            isPullSpent = true
            pullRefreshes += 1
            Task {
                isRefreshing = true
                defer { isRefreshing = false }
                await load(force: true)
            }
        }
    }

    /// Everything below the hero.
    private var shelves: some View {
        VStack(alignment: .leading, spacing: Spacing.xxLarge) {
            if hub.catalog.isConnected {
                personalContent
            } else {
                signedOutContent
            }
        }
        .padding(.bottom, Spacing.xxxLarge)
    }

    // MARK: Hero

    /// The songs the hero offers, and why: the most recently played song (recorded the moment
    /// it starts) followed by the ones before it, else a liked song, else the top of the charts.
    private struct HeroFeature {
        let eyebrow: LocalizedStringKey
        let tracks: [Track]
    }

    private var hero: HeroFeature? {
        if !recentTracks.isEmpty {
            return HeroFeature(eyebrow: "Pick Up Where You Left Off", tracks: recentTracks)
        }
        if hub.catalog.isConnected, let liked = liked.value, !liked.isEmpty {
            return HeroFeature(eyebrow: "From Your Liked Music", tracks: liked)
        }
        if let trending = trending.value, !trending.isEmpty {
            return HeroFeature(eyebrow: "Trending Now", tracks: trending)
        }
        return nil
    }

    /// Whether a song for the hero may still arrive, so it holds its place instead of popping in.
    private var isHeroPending: Bool {
        (hub.catalog.isConnected && supports(.likedSongs) && isPending(liked)) || isPending(trending)
    }

    private var showsHero: Bool { hero != nil || isHeroPending }

    /// Whether the hero is under the window's toolbar, which then draws no bar.
    /// The sheet reaching the toolbar is what ends it, the same moment the artwork behind is
    /// dropped, so the toolbar never blurs the artwork on its way to showing the page.
    private var isOverHero: Bool { showsHero && !isHeroCovered }

    /// As tall as the page is wide, but never more than about half of it.
    private var heroHeight: CGFloat {
        min(pageSize.width, pageSize.height * Layout.homeHeroMaxHeightFraction)
    }

    // MARK: Signed in

    @ViewBuilder private var personalContent: some View {
        if !showsHero {
            Text(greeting)
                .font(Typography.greeting)
                .padding(.horizontal, Spacing.large)
                .accessibilityAddTraits(.isHeader)
        }

        playlistTiles

        if supports(.likedSongs) {
            trackShelf(
                "Liked Music",
                subtitle: String(localized: "Songs you've liked on \(hub.current.name)"),
                state: liked,
                style: .columns,
                retry: { await loadLiked(force: true) }
            )
        }

        onRepeatShelf

        if supports(.recentlyAdded) {
            recentlyAddedShelf
        }

        if supports(.newFromSubscriptions) {
            trackShelf(
                "New From Your Subscriptions",
                subtitle: String(localized: "Latest music from channels you follow"),
                state: subscriptionUploads,
                style: .columns,
                retry: { await loadSubscriptionUploads(force: true) }
            )
        }

        trendingShelf
    }

    /// Shortcuts to the first few playlists, each tile tinted by its own blurred artwork.
    @ViewBuilder private var playlistTiles: some View {
        switch library.playlists {
        case .idle, .loading:
            VStack(alignment: .leading, spacing: Spacing.medium) {
                SectionHeader(title: "Your Playlists")
                    .padding(.horizontal, Spacing.large)
                ShelfLoadingView()
            }
        case .failed(let error):
            VStack(alignment: .leading, spacing: Spacing.medium) {
                SectionHeader(title: "Your Playlists")
                InlineErrorView(error: error) {
                    Task { await library.loadPlaylists() }
                }
            }
            .padding(.horizontal, Spacing.large)
        case .loaded(let playlists) where playlists.isEmpty:
            EmptyView()
        case .loaded(let playlists):
            let shown = playlists.prefix(isWideLayout ? HomeContent.wideQuickPicks : HomeContent.quickPicks)
            VStack(alignment: .leading, spacing: Spacing.medium) {
                SectionHeader(title: "Your Playlists", actionTitle: "See All") {
                    router.selectedTab = .playlists
                }
                LazyVGrid(
                    columns: [GridItem(.adaptive(minimum: Layout.quickTileMinWidth), spacing: Spacing.medium)],
                    spacing: Spacing.medium
                ) {
                    ForEach(shown) { playlist in
                        NavigationLink(value: playlist) {
                            PlaylistTile(playlist: playlist)
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
            .padding(.horizontal, Spacing.large)
        }
    }

    /// The songs played most often lately.
    @ViewBuilder private var onRepeatShelf: some View {
        let tracks = recentPlays
            .filter { $0.source == hub.current.rawValue && $0.playCount >= HomeContent.onRepeatMinPlays }
            .sorted { $0.playCount > $1.playCount }
            .prefix(Layout.songColumnsShown)
            .map(\.track)
        if !tracks.isEmpty {
            trackShelf(
                "On Repeat",
                subtitle: String(localized: "Songs you keep coming back to"),
                state: .loaded(tracks),
                style: .columns,
                retry: {}
            )
        }
    }

    /// The newest songs across the user's playlists: the very latest as a featured card, then
    /// the rest in columns with how long ago each was added.
    @ViewBuilder private var recentlyAddedShelf: some View {
        switch recentlyAdded {
        case .idle, .loading:
            VStack(alignment: .leading, spacing: Spacing.medium) {
                SectionHeader(title: "Recently Added")
                    .padding(.horizontal, Spacing.large)
                ShelfLoadingView()
            }
        case .failed(let error):
            VStack(alignment: .leading, spacing: Spacing.medium) {
                SectionHeader(title: "Recently Added")
                InlineErrorView(error: error) {
                    Task { await loadRecentlyAdded(force: true) }
                }
            }
            .padding(.horizontal, Spacing.large)
        case .loaded(let entries):
            if let newest = entries.first {
                let tracks = entries.map(\.track)
                let rest = Array(entries.dropFirst().prefix(Layout.songColumnsShown))
                VStack(alignment: .leading, spacing: Spacing.medium) {
                    // "Show All" only appears when the shelf is hiding some songs.
                    SectionHeader(
                        title: "Recently Added",
                        subtitle: hub.current == .appleMusic
                            ? String(localized: "New in your library")
                            : String(localized: "New in your playlists"),
                        actionTitle: "Show All",
                        action: entries.count > rest.count + 1 ? { isShowingAllRecentlyAdded = true } : nil
                    )
                    .padding(.horizontal, Spacing.large)

                    FeaturedTrackCard(track: newest.track, addedAt: newest.addedAt) {
                        player.play(tracks)
                    }
                    .padding(.horizontal, Spacing.large)

                    if !rest.isEmpty {
                        SongColumns(tracks: rest.map(\.track), pageWidth: pageSize.width) { index, track in
                            SongRow(for: track) {
                                player.play(tracks, startingAt: index + 1)
                            } label: {
                                TrackRow(track: track, isCurrent: player.currentTrack?.id == track.id) {
                                    Text(rest[index].addedAt, format: .relative(presentation: .named))
                                        .font(Typography.caption)
                                        .foregroundStyle(Palette.textSecondary)
                                }
                            }
                            .pointerHover(.highlight)
                        }
                    }
                }
            }
        }
    }

    private func supports(_ capability: CatalogCapabilities) -> Bool {
        hub.catalog.capabilities.contains(capability)
    }

    private var greeting: String {
        let hour = Calendar.current.component(.hour, from: .now)
        let salutation = switch hour {
        case HomeContent.morningStartHour..<HomeContent.afternoonStartHour: String(localized: "Good morning")
        case HomeContent.afternoonStartHour..<HomeContent.eveningStartHour: String(localized: "Good afternoon")
        default: String(localized: "Good evening")
        }
        guard let firstName else { return salutation }
        return String(localized: "\(salutation), \(firstName)")
    }

    // MARK: Signed out

    @ViewBuilder private var signedOutContent: some View {
        if !showsHero {
            Text(greeting)
                .font(Typography.greeting)
                .padding(.horizontal, Spacing.large)
                .accessibilityAddTraits(.isHeader)
        }

        VStack(alignment: .leading, spacing: Spacing.medium) {
            Label("Make Home Yours", systemImage: "sparkles")
                .font(Typography.headline)
            Text(hub.catalog.connectPrompt)
                .font(Typography.footnote)
                .foregroundStyle(Palette.textSecondary)
            ConnectAccountButton()
                // A full-width button would stretch across the whole iPad screen.
                .frame(maxWidth: isWideLayout ? Layout.buttonMaxWidth : .infinity)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(Spacing.large)
        .glassEffect(.regular, in: .rect(cornerRadius: Radius.large))
        .padding(.horizontal, Spacing.large)

        trendingShelf
    }

    // MARK: Shared shelves

    @ViewBuilder private var trendingShelf: some View {
        Group {
            // Signed out without an API key, the connect prompt already explains what's
            // missing; signed in, the chart is a bonus, so a problem just hides it.
            if case .failed(let error) = trending, error.offersAccountConnection || hub.catalog.isConnected {
                EmptyView()
            } else {
                trackShelf(
                    "Trending Now",
                    subtitle: hub.catalog.chartDescription,
                    state: trending.map { Array($0.prefix(HomeContent.trendingPreviewCount)) },
                    style: .carousel,
                    actionTitle: "See All",
                    action: { _ in router.selectedTab = .discover },
                    retry: { await loadTrending(force: true) }
                )
            }
        }
        .task {
            await loadTrending(force: false)
        }
    }

    private enum ShelfStyle {
        case carousel
        /// Four songs to a column, swiped through sideways, like an artist's Top Songs.
        case columns
    }

    /// A titled shelf of tracks. Empty shelves disappear; failures show an inline error.
    /// The header action defaults to playing every track in the shelf.
    @ViewBuilder
    private func trackShelf(
        _ title: LocalizedStringKey,
        subtitle: String? = nil,
        state: LoadState<[Track]>,
        style: ShelfStyle,
        actionTitle: LocalizedStringKey = "Play All",
        action: (([Track]) -> Void)? = nil,
        retry: @escaping () async -> Void
    ) -> some View {
        switch state {
        case .idle, .loading:
            VStack(alignment: .leading, spacing: Spacing.medium) {
                SectionHeader(title: title, subtitle: subtitle)
                    .padding(.horizontal, Spacing.large)
                ShelfLoadingView()
            }
        case .failed(let error):
            VStack(alignment: .leading, spacing: Spacing.medium) {
                SectionHeader(title: title, subtitle: subtitle)
                InlineErrorView(error: error) {
                    Task { await retry() }
                }
            }
            .padding(.horizontal, Spacing.large)
        case .loaded(let tracks) where tracks.isEmpty:
            EmptyView()
        case .loaded(let tracks):
            VStack(alignment: .leading, spacing: Spacing.medium) {
                SectionHeader(title: title, subtitle: subtitle, actionTitle: actionTitle) {
                    if let action { action(tracks) } else { player.play(tracks) }
                }
                .padding(.horizontal, Spacing.large)

                switch style {
                case .carousel:
                    TrackCarousel(tracks: tracks)
                case .columns:
                    SongColumns(tracks: Array(tracks.prefix(Layout.songColumnsShown)), pageWidth: pageSize.width) { index, track in
                        SongRow(for: track) {
                            player.play(tracks, startingAt: index)
                        } label: {
                            TrackRow(track: track, isCurrent: player.currentTrack?.id == track.id)
                        }
                        .pointerHover(.highlight)
                    }
                }
            }
        }
    }

    /// The songs played lately on this service, newest first.
    private var recentTracks: [Track] {
        Array(
            recentPlays
                .lazy
                .filter { $0.source == hub.current.rawValue }
                .prefix(HomeContent.recentsLimit)
                .map(\.track)
        )
    }

    private func isPending<Value>(_ state: LoadState<Value>) -> Bool {
        switch state {
        case .idle, .loading: true
        case .loaded, .failed: false
        }
    }

    // MARK: Loading

    private func load(force: Bool) async {
        if loadedService != hub.current {
            loadedService = hub.current
            liked = .idle
            subscriptionUploads = .idle
            recentlyAdded = .idle
            trending = .idle
            firstName = nil
        }
        if hub.catalog.isConnected {
            async let likedLoad: Void = loadLiked(force: force)
            async let uploadsLoad: Void = loadSubscriptionUploads(force: force)
            async let profileLoad: Void = loadFirstName(force: force)
            async let trendingLoad: Void = loadTrending(force: force)
            // Recently Added reads the playlists, so it waits for them.
            await loadPlaylists(force: force)
            await loadRecentlyAdded(force: force)
            _ = await (likedLoad, uploadsLoad, profileLoad, trendingLoad)
        } else {
            liked = .idle
            subscriptionUploads = .idle
            recentlyAdded = .idle
            firstName = nil
            // The Trending shelf loads itself when it appears; only a pull-to-refresh reloads it here.
            if force { await loadTrending(force: true) }
        }
    }

    private func loadLiked(force: Bool) async {
        guard supports(.likedSongs), force || liked.value == nil else { return }
        if let error = await refreshContent($liked, operation: { try await hub.catalog.likedSongs() }) {
            refreshError = error
        }
    }

    private func loadSubscriptionUploads(force: Bool) async {
        guard supports(.newFromSubscriptions), force || subscriptionUploads.value == nil else { return }
        if let error = await refreshContent($subscriptionUploads, operation: { try await hub.catalog.newFromSubscriptions() }) {
            refreshError = error
        }
    }

    private func loadPlaylists(force: Bool) async {
        guard force || library.playlists.value == nil else { return }
        await library.loadPlaylists()
    }

    private func loadRecentlyAdded(force: Bool) async {
        guard supports(.recentlyAdded), force || recentlyAdded.value == nil else { return }
        // A playlist problem already shows on the playlists shelf, so this one just stays hidden.
        let playlists = library.playlists.value ?? []
        guard hub.current == .appleMusic || !playlists.isEmpty else {
            recentlyAdded = .loaded([])
            return
        }
        if let error = await refreshContent($recentlyAdded, operation: { try await hub.catalog.recentlyAdded(to: playlists) }) {
            refreshError = error
        }
    }

    private func loadTrending(force: Bool) async {
        guard force || trending.value == nil else { return }
        // Signed in, the chart is a bonus shelf: a failed refresh stays quiet.
        let error = await refreshContent($trending, operation: { try await hub.catalog.trending() })
        if let error, !hub.catalog.isConnected {
            refreshError = error
        }
    }

    private func loadFirstName(force: Bool) async {
        guard force || firstName == nil else { return }
        firstName = await hub.catalog.profileName()
    }
}

// MARK: - Hero

/// The top of Home, like an artist's header: the featured song's artwork edge to edge, fading
/// into a blurred, saturated copy of itself that glows down into the page. The greeting sits
/// over it, with the song on a pane of glass. Pulling down stretches the artwork; scrolling
/// down, the artwork lags behind so the page's sheet slides up over it.
private struct HomeHero: View {
    let greeting: String
    let eyebrow: LocalizedStringKey?
    /// Nil while the song is still on its way.
    let track: Track?
    let height: CGFloat
    let play: () -> Void

    static let placeholderSymbol = "music.note.house"

    static func artworkURL(for track: Track?) -> URL? {
        track.flatMap { $0.largeArtworkURL ?? $0.artworkURL }
    }

    var body: some View {
        // The greeting and the song stay inside the safe area; the artwork behind them runs
        // under the side edges too, like a vertical bar on a folding display.
        info
            .frame(maxWidth: .infinity, alignment: .bottom)
            .frame(height: height, alignment: .bottom)
            .heroArtwork(
                url: Self.artworkURL(for: track),
                height: height,
                placeholderSymbol: Self.placeholderSymbol,
                parallaxRate: Layout.heroParallaxRate
            )
    }

    private var info: some View {
        VStack(alignment: .leading, spacing: Spacing.medium) {
            Text(greeting)
                .font(Typography.heroGreeting)
                .foregroundStyle(Palette.onPlayer)
                .lineLimit(Layout.cardTitleLineLimit)
                .minimumScaleFactor(HomeContent.greetingMinimumScale)
                .shadow(color: Palette.scrim, radius: Elevation.shadowRadius / 2)
                .accessibilityAddTraits(.isHeader)
            if let track {
                nowCard(for: track)
                    .transition(.opacity.combined(with: .move(edge: .bottom)))
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(Spacing.large)
        // Clear of the page's sheet, which rises over the hero's bottom edge.
        .padding(.bottom, Layout.heroSheetOverlap)
        .animation(Motion.standard, value: track?.id)
    }

    private func nowCard(for track: Track) -> some View {
        HStack(spacing: Spacing.medium) {
            ArtworkView(url: track.artworkURL, size: ArtworkSize.row, cornerRadius: Radius.small)
            VStack(alignment: .leading, spacing: Spacing.xxSmall) {
                if let eyebrow {
                    Text(eyebrow)
                        .font(Typography.badge)
                        .textCase(.uppercase)
                        .foregroundStyle(Palette.textSecondary)
                }
                Text(track.title)
                    .font(Typography.headline)
                    .lineLimit(1)
                Text(track.artist)
                    .font(Typography.rowSubtitle)
                    .foregroundStyle(Palette.textSecondary)
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .accessibilityElement(children: .combine)

            Button(action: play) {
                // Just the symbol: the glass card around it is background enough.
                Image(systemName: "play.fill")
                    .font(Typography.headerPlay)
                    .foregroundStyle(Palette.textPrimary)
                    .frame(width: TouchTarget.minimum, height: TouchTarget.minimum)
                    .contentShape(.rect)
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Play \(track.title)")
        }
        .padding(Spacing.medium)
        .glassEffect(.regular, in: .rect(cornerRadius: Radius.large))
        .trackContextMenu(for: track)
        // Light text and dark glass, whatever the appearance, since it always sits on artwork.
        .environment(\.colorScheme, .dark)
    }
}

// MARK: - Cards

/// The newest song added, like an artist's Latest Release, set on its own blurred artwork.
private struct FeaturedTrackCard: View {
    let track: Track
    let addedAt: Date
    let play: () -> Void

    @Environment(PlayerController.self) private var player

    var body: some View {
        Button(action: play) {
            HStack(spacing: Spacing.large) {
                ArtworkView(
                    url: track.largeArtworkURL ?? track.artworkURL,
                    size: ArtworkSize.latestRelease,
                    cornerRadius: Radius.medium
                )
                .shadow(color: Palette.shadow, radius: Elevation.shadowRadius / 2, y: Elevation.shadowOffsetY / 2)

                VStack(alignment: .leading, spacing: Spacing.xxSmall) {
                    Text("Newest Addition")
                        .font(Typography.badge)
                        .textCase(.uppercase)
                        .foregroundStyle(Palette.textSecondary)
                    Text(track.title)
                        .font(Typography.headline)
                        .foregroundStyle(player.currentTrack?.id == track.id ? Palette.brand : Palette.textPrimary)
                        .lineLimit(Layout.cardTitleLineLimit)
                    Text(track.artist)
                        .font(Typography.rowSubtitle)
                        .foregroundStyle(Palette.textSecondary)
                        .lineLimit(1)
                    Text(addedAt, format: .relative(presentation: .named))
                        .font(Typography.caption)
                        .foregroundStyle(Palette.textSecondary)
                }
                .frame(maxWidth: .infinity, alignment: .leading)

                Image(systemName: "play.fill")
                    .font(Typography.headerPlay)
                    .foregroundStyle(Palette.textPrimary)
                    .frame(width: TouchTarget.secondary, height: TouchTarget.secondary)
                    .accessibilityHidden(true)
            }
            .padding(Spacing.large)
            .background { BlurredArtwork(url: track.artworkURL, radius: BlurRadius.card) }
            .clipShape(.rect(cornerRadius: Radius.large))
            .contentShape(.rect(cornerRadius: Radius.large))
            // Light text, whatever the appearance, since it sits on artwork.
            .environment(\.colorScheme, .dark)
        }
        .buttonStyle(.plain)
        .pointerHover(.lift)
        .trackContextMenu(for: track)
        .accessibilityElement(children: .combine)
        .accessibilityHint("Plays the songs added recently")
    }
}

/// A playlist shortcut: small artwork and its name on a wash of the artwork's own colors.
private struct PlaylistTile: View {
    let playlist: Playlist

    var body: some View {
        HStack(spacing: Spacing.medium) {
            ArtworkView(
                url: playlist.artworkURL,
                size: ArtworkSize.quickTile,
                cornerRadius: Radius.small,
                placeholderSymbol: "music.note.list"
            )
            Text(playlist.title)
                .font(Typography.cardTitle)
                .foregroundStyle(Palette.textPrimary)
                .lineLimit(Layout.cardTitleLineLimit)
                .frame(maxWidth: .infinity, alignment: .leading)
        }
        .padding(Spacing.small)
        .background { BlurredArtwork(url: playlist.artworkURL, radius: BlurRadius.tile) }
        .clipShape(.rect(cornerRadius: Radius.medium))
        .contentShape(.rect(cornerRadius: Radius.medium))
        .environment(\.colorScheme, .dark)
        .pointerHover(.lift)
        .accessibilityElement(children: .combine)
    }
}

private enum HomeContent {
    /// How many recent plays the hero's Play queues up, newest first.
    static let recentsLimit = 12
    static let trendingPreviewCount = 10
    /// Playlist shortcuts: two columns of three on iPhone, more across on iPad.
    static let quickPicks = 6
    static let wideQuickPicks = 8
    /// How many plays put a song On Repeat.
    static let onRepeatMinPlays = 2
    /// A long name in the greeting shrinks this far before wrapping.
    static let greetingMinimumScale: CGFloat = 0.7
    static let morningStartHour = 5
    static let afternoonStartHour = 12
    static let eveningStartHour = 17
}

#Preview {
    HomeView()
        .appEnvironment(.preview())
}
