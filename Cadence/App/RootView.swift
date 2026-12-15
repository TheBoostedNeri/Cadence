import SwiftUI

struct RootView: View {
    @AppStorage(StorageKey.hasCompletedOnboarding) private var hasCompletedOnboarding = false

    var body: some View {
        ZStack {
            if hasCompletedOnboarding {
                MainTabView()
                    .transition(.opacity)
            } else {
                OnboardingView {
                    hasCompletedOnboarding = true
                }
                .transition(.opacity)
            }
        }
        .animation(Motion.standard, value: hasCompletedOnboarding)
    }
}

struct MainTabView: View {
    @Environment(AppRouter.self) private var router
    @Environment(PlayerController.self) private var player
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.isWideLayout) private var isWideLayout
    @Environment(ServiceHub.self) private var hub
    @Environment(LibraryStore.self) private var library
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    @Environment(DownloadStore.self) private var downloads
    @Namespace private var nowPlayingTransition

    #if os(macOS)
    /// Mac windows show Now Playing in a panel beside the app instead of covering it, so people
    /// can keep browsing while it plays (and YouTube's video stays visible). iPhone and iPad
    /// cover the app with it, as Apple Music does.
    private var isPanelOpen: Bool { player.isNowPlayingPresented }
    #endif

    var body: some View {
        @Bindable var router = router

        windowContent
        // The Mac's sidebar lists every playlist by name, so they load with the window.
        // Elsewhere they wait for the Playlists tab.
        #if os(macOS)
        .task(id: SidebarLibrary(service: hub.current, isConnected: hub.catalog.isConnected, hasSidebar: isWideLayout)) {
            if isWideLayout && hub.catalog.isConnected && library.playlists.value == nil {
                await library.loadPlaylists()
            }
        }
        #endif
        .onChange(of: library.playlists.value?.map(\.id)) { _, ids in
            // A deleted playlist, or one from another service, can't stay selected.
            if case .playlist(let id) = router.selectedTab, ids?.contains(id) != true {
                router.selectedTab = .playlists
            }
        }
        #if os(iOS)
        // Full screen, status bar included, like Apple Music. The zoom from the mini player also
        // gives it the swipe down to close.
        .fullScreenCover(
            isPresented: Binding(
                get: { player.isNowPlayingPresented },
                set: { player.isNowPlayingPresented = $0 }
            )
        ) {
            NowPlayingView()
                .navigationTransition(.zoom(sourceID: NowPlayingTransition.sourceID, in: nowPlayingTransition))
        }
        #endif
        #if os(iOS)
        // The Mac shows Settings in its own window instead.
        .sheet(isPresented: $router.isAccountPresented) {
            AccountView()
        }
        #endif
        // Theatre Mode offers the playlists, and shows download problems, in its own pane.
        .addToPlaylistSheet(isActive: !player.isNowPlayingPresented && !router.isTheatreActive)
        .errorAlert(Binding(
            get: { router.isTheatreActive ? nil : downloads.failure },
            set: { downloads.failure = $0 }
        ))
        .background(alignment: .bottomLeading) {
            // The YouTube player lives here whenever Now Playing isn't showing a music video:
            // songs show their artwork there instead, and Now Playing may be closed. Moving it
            // makes WebKit pause, which `webViewDidMove` resumes. It's tucked into a corner, away
            // from the content, and takes no clicks or taps.
            if !player.showsVideoInNowPlaying {
                YouTubePlayerView(webView: player.webView, onAttach: { player.webViewDidMove() })
                    .frame(width: Layout.hiddenPlayerSide, height: Layout.hiddenPlayerSide)
                    .opacity(Opacity.hiddenPlayer)
                    .allowsHitTesting(false)
                    .accessibilityHidden(true)
            }
        }
        #if os(iOS)
        // On the Mac, watching the paths here stops every tab but the one shown at launch from
        // opening pages (a SwiftUI quirk), and Now Playing is always the panel there anyway.
        .onChange(of: router.paths) {
            // "Go to Album" and "Go to Artist" open in the tab, so the full-screen player makes way.
            player.isNowPlayingPresented = false
        }
        #endif
        .onChange(of: scenePhase) { _, phase in
            switch phase {
            case .active: player.handleAppDidBecomeActive()
            case .background: player.handleAppDidEnterBackground()
            default: break
            }
        }
        // The app color chosen in Settings, for system controls and everything presented from here.
        .tint(Palette.brand)
    }

    /// The Mac's Now Playing panel is a plain column rather than an inspector: the inspector tries
    /// to grow the window as it opens, and near a screen edge gives up partway, shoving the sidebar
    /// sideways until the animation ends. The column just narrows the content beside it.
    ///
    /// Theatre Mode takes the whole window in their place: the usual window steps back, blurring
    /// away, as Theatre Mode settles in front. The hidden YouTube player (see `body`) stays
    /// where it is throughout, so the music never stops.
    @ViewBuilder private var windowContent: some View {
        #if os(macOS)
        ZStack {
            if router.isTheatreActive {
                TheatreView()
                    .transition(isReduceMotionEnabled ? .opacity : AnyTransition(TheatreArrival()))
                    .zIndex(1)
            } else {
                HStack(spacing: Spacing.none) {
                    tabs
                    if isPanelOpen {
                        NowPlayingView(presentation: .sidePanel)
                            .frame(width: Layout.nowPlayingPanelWidth)
                            .transition(.move(edge: .trailing))
                    }
                }
                .animation(Motion.standard, value: isPanelOpen)
                .transition(isReduceMotionEnabled ? .opacity : AnyTransition(TheatreRecede()))
            }
        }
        .animation(Theatre.enter, value: router.isTheatreActive)
        #else
        tabs
        #endif
    }

    @ViewBuilder private var tabs: some View {
        #if os(iOS)
        phoneAndPadTabs
        #else
        macTabs
        #endif
    }

    #if os(iOS)
    private var phoneAndPadTabs: some View {
        @Bindable var router = router

        return TabView(selection: $router.selectedTab) {
            Tab("Home", systemImage: "house.fill", value: AppTab.home) {
                HomeView()
            }
            Tab("Discover", systemImage: "square.grid.2x2", value: AppTab.discover) {
                DiscoverView()
            }
            Tab("Playlists", systemImage: "music.note.list", value: AppTab.playlists) {
                PlaylistsView()
            }
            Tab("Recents", systemImage: "clock.arrow.circlepath", value: AppTab.recents) {
                RecentsView()
            }
            Tab(value: AppTab.search, role: .search) {
                SearchView()
            }
        }
        .tabViewStyle(.sidebarAdaptable)
        .tabBarMinimizeBehavior(.onScrollDown)
        .miniPlayerAccessory(transition: nowPlayingTransition)
    }
    #else
    /// Apple Music's sidebar: search at the top, then the service, the library, and every
    /// playlist by name, with the picked page beside it.
    ///
    /// This is a split view rather than a sidebar `TabView`: on the Mac, a `TabView` lets only one
    /// tab's navigation stack drive the window (normally Home's, the one shown at launch), so
    /// links, "Go to Album" and "Go to Artist" did nothing in the other tabs, and a page pushed in
    /// one tab stayed on screen in the next. Here the detail column holds the one navigation
    /// stack, showing the selected tab's page and the pages pushed onto it, which `AppRouter`
    /// keeps for each tab. Each page in the stack brings the floating player bar (see
    /// `pushedPage`), so it covers the content and not the sidebar.
    private var macTabs: some View {
        NavigationSplitView {
            MacSidebar(playlists: sidebarPlaylists)
        } detail: {
            NavigationStack(path: macPath(for: router.selectedTab)) {
                macPage(for: router.selectedTab)
                    .pushedPage()
            }
            // Each tab gets its own stack, so switching never animates one tab's pages into another's.
            .id(router.selectedTab)
        }
    }

    /// A tab's pages, for the detail column's stack. A stack being replaced because another
    /// tab was picked empties its path as it goes; that's ignored, so each tab keeps its pages.
    private func macPath(for tab: AppTab) -> Binding<NavigationPath> {
        Binding(
            get: { router.paths[tab] ?? NavigationPath() },
            set: { path in
                guard router.selectedTab == tab else { return }
                router.paths[tab] = path
            }
        )
    }

    /// The page at the root of a tab's stack on the Mac.
    @ViewBuilder private func macPage(for tab: AppTab) -> some View {
        switch tab {
        case .home: HomeView()
        case .discover: DiscoverView()
        case .playlists: PlaylistsView()
        case .recents: RecentsView()
        case .search: SearchView()
        case .playlist(let id):
            if let playlist = sidebarPlaylists.first(where: { $0.id == id }) {
                SidebarPlaylistView(playlist: playlist)
            } else {
                PlaylistsView()
            }
        }
    }
    #endif

    /// The playlists listed by name in the sidebar.
    private var sidebarPlaylists: [Playlist] {
        hub.catalog.isConnected ? library.playlists.value ?? [] : []
    }
}

/// What the sidebar's playlists depend on.
private struct SidebarLibrary: Hashable {
    let service: MusicService
    let isConnected: Bool
    let hasSidebar: Bool
}

/// A playlist picked in the sidebar, with its own navigation stack.
private struct SidebarPlaylistView: View {
    let playlist: Playlist

    var body: some View {
        TabNavigationStack(.playlist(playlist.id)) {
            PlaylistDetailView(playlist: playlist)
                .catalogPageDestinations()
        }
    }
}

#if os(macOS)
/// The Mac window's sidebar. Picking a row selects its tab in `AppRouter`.
private struct MacSidebar: View {
    let playlists: [Playlist]
    @Environment(AppRouter.self) private var router
    @Environment(ServiceHub.self) private var hub

    private var selection: Binding<AppTab?> {
        Binding(
            get: { router.selectedTab },
            set: { if let tab = $0 { router.selectedTab = tab } }
        )
    }

    var body: some View {
        List(selection: selection) {
            Label("Search", systemImage: "magnifyingglass")
                .tag(AppTab.search)
            Section(hub.current.name) {
                Label("Home", systemImage: "house")
                    .tag(AppTab.home)
                Label("Discover", systemImage: "square.grid.2x2")
                    .tag(AppTab.discover)
            }
            Section("Library") {
                Label("Recently Played", systemImage: "clock")
                    .tag(AppTab.recents)
            }
            Section("Playlists") {
                Label("All Playlists", systemImage: "square.grid.2x2")
                    .tag(AppTab.playlists)
                ForEach(playlists) { playlist in
                    Label(playlist.title, systemImage: "music.note.list")
                        .tag(AppTab.playlist(playlist.id))
                }
            }
        }
        .listStyle(.sidebar)
    }
}
#endif

private enum NowPlayingTransition {
    static let sourceID = "now-playing"
}

#if os(iOS)
private extension View {
    /// The mini player in the tab bar's bottom accessory.
    func miniPlayerAccessory(transition: Namespace.ID) -> some View {
        tabViewBottomAccessory {
            MiniPlayerView()
                .matchedTransitionSource(id: NowPlayingTransition.sourceID, in: transition)
        }
    }
}
#endif

#Preview {
    RootView()
        .appEnvironment(.preview())
}
