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
    @Namespace private var nowPlayingTransition


    var body: some View {
        @Bindable var router = router

        windowContent
        // The Mac's sidebar lists every playlist by name, so they load with the window.
        // Elsewhere they wait for the Playlists tab.
        .onChange(of: library.playlists.value?.map(\.id)) { _, ids in
            // A deleted playlist, or one from another service, can't stay selected.
            if case .playlist(let id) = router.selectedTab, ids?.contains(id) != true {
                router.selectedTab = .playlists
            }
        }
        #if targetEnvironment(macCatalyst)
        // On the Mac a full-screen cover stops short of the strip behind the window buttons,
        // and its content loses the app's environment. Now Playing slides up over the whole
        // window instead, as the cover does on iPad.
        .overlay {
            if player.isNowPlayingPresented {
                NowPlayingView()
                    .background(Palette.playerBackground.ignoresSafeArea())
                    .transition(.move(edge: .bottom))
            }
        }
        .animation(Motion.cover, value: player.isNowPlayingPresented)
        #else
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
        .sheet(isPresented: $router.isAccountPresented) {
            AccountView()
        }
        .addToPlaylistSheet(isActive: !player.isNowPlayingPresented)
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
        .onChange(of: router.paths) {
            // "Go to Album" and "Go to Artist" open in the tab, so the full-screen player makes way.
            player.isNowPlayingPresented = false
        }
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
    @ViewBuilder private var windowContent: some View {
        tabs
    }

    @ViewBuilder private var tabs: some View {
        phoneAndPadTabs
    }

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

    /// The playlists listed by name in the sidebar.
    private var sidebarPlaylists: [Playlist] {
        hub.catalog.isConnected ? library.playlists.value ?? [] : []
    }
}

/// A playlist picked in the sidebar, with its own navigation stack.
private struct SidebarPlaylistView: View {
    let playlist: Playlist
    @Environment(AppRouter.self) private var router

    var body: some View {
        NavigationStack(path: router.path(for: .playlist(playlist.id))) {
            PlaylistDetailView(playlist: playlist)
                .catalogPageDestinations()
        }
    }
}

private enum NowPlayingTransition {
    static let sourceID = "now-playing"
}

private extension View {
    /// The mini player in the tab bar's bottom accessory.
    func miniPlayerAccessory(transition: Namespace.ID) -> some View {
        tabViewBottomAccessory {
            MiniPlayerView()
                .matchedTransitionSource(id: NowPlayingTransition.sourceID, in: transition)
        }
    }
}

#Preview {
    RootView()
        .appEnvironment(.preview())
}
