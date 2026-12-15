import SwiftData
import SwiftUI

/// Creates the app's long-lived services once and injects them into the SwiftUI environment.
final class AppEnvironment {
    let auth: GoogleAuthService
    let api: YouTubeAPIClient
    #if os(iOS)
    let appleMusic: AppleMusicCatalog
    #endif
    let hub: ServiceHub
    let library: LibraryStore
    let player: PlayerController
    let lyrics: LyricsService
    let catalogBrowser: CatalogBrowser
    let likes: YouTubeLikes
    let downloads: DownloadStore
    let router: AppRouter
    let search: SearchSession
    let homeFeed: HomeFeed
    let modelContainer: ModelContainer

    init(config: AppConfig, modelContainer: ModelContainer) {
        self.modelContainer = modelContainer
        auth = GoogleAuthService(config: config)
        api = YouTubeAPIClient(config: config, auth: auth)
        #if os(iOS)
        appleMusic = AppleMusicCatalog(config: config)
        hub = ServiceHub(youtube: api, appleMusic: appleMusic)
        #else
        hub = ServiceHub(youtube: api)
        #endif
        library = LibraryStore(hub: hub)
        homeFeed = HomeFeed(hub: hub, library: library)
        router = AppRouter()
        search = SearchSession()
        player = PlayerController(config: config)
        lyrics = LyricsService()
        catalogBrowser = CatalogBrowser(config: config)
        likes = YouTubeLikes(api: api, auth: auth)
        downloads = DownloadStore(context: modelContainer.mainContext)

        let matcher = YouTubeMatcher(api: api)
        player.matchYouTubeVideo = { track in
            try await matcher.match(track)
        }
        let versions = SongVersions(api: api)
        player.findOtherVersion = { track, wantsVideo in
            try await versions.otherVersion(of: track, wantsVideo: wantsVideo)
        }
        let catalogBrowser = catalogBrowser
        player.findAutoplayTracks = { track in
            try await catalogBrowser.autoplayTracks(after: track)
        }

        let library = library
        // Songs from Apple's catalog get their YouTube video before they're added to a playlist.
        library.matchYouTubeVideo = { track in
            try await matcher.match(track)
        }

        // Downloads: album songs find their video first, and lyrics are saved with each song.
        let downloads = downloads
        let lyrics = lyrics
        downloads.matchYouTubeVideo = { track in
            try await matcher.match(track)
        }
        downloads.findLyrics = { track in
            (try? await lyrics.lyrics(for: track, duration: track.duration)) ?? nil
        }
        lyrics.savedLyrics = { [weak downloads] track in
            guard let downloads, downloads.isEnabled else { return nil }
            return downloads.savedLyrics(forVideoID: track.id)
        }
        player.downloadedAudio = { [weak downloads] videoID in
            guard let downloads, downloads.isEnabled else { return nil }
            return downloads.audioFile(forVideoID: videoID)
        }
        hub.onServiceChanged = {
            library.reset()
        }

        let recents = RecentsStore(context: modelContainer.mainContext)
        player.onTrackStarted = { [weak downloads] track in
            recents.record(downloads?.withOnlineArtwork(track) ?? track)
        }
    }

    static func live() -> AppEnvironment {
        // Before anything downloads, so every response can be kept.
        URLCache.shared = URLCache(
            memoryCapacity: NetworkCache.memoryCapacity,
            diskCapacity: NetworkCache.diskCapacity
        )
        return AppEnvironment(config: .load(), modelContainer: .recents(inMemory: false))
    }

    static func preview() -> AppEnvironment {
        AppEnvironment(config: .load(), modelContainer: .recents(inMemory: true))
    }
}

/// App-wide navigation state.
@Observable
final class AppRouter {
    var selectedTab: AppTab = .home
    var isAccountPresented = false
    /// Songs waiting for the "Add to Playlist" sheet: one from a song's menu, or several picked
    /// with Select.
    var pendingPlaylistAddition: PlaylistAddition?
    /// Each tab's navigation stack, so "Go to Album" and "Go to Artist" can open pages in it.
    var paths: [AppTab: NavigationPath] = [:]
    /// Theatre Mode on the Mac: the whole window becomes a lean-back, console-style Cadence.
    /// Never remembered, so the app always opens as usual.
    var isTheatreActive = false
    /// Theatre Mode's section, picked in its top bar, like a tab. Another section starts from
    /// its top, but the stage is only visited: leaving it returns to the page it was opened from.
    var theatreScreen = TheatreScreen.home {
        didSet {
            guard theatreScreen != oldValue else { return }
            if theatreScreen == .stage {
                theatreReturn = oldValue
            } else if !(oldValue == .stage && theatreScreen == theatreReturn) {
                theatrePath = []
            }
        }
    }
    /// Pages opened on top of Theatre Mode's section, like a tab's navigation stack.
    var theatrePath: [TheatrePage] = []
    /// The section the stage was opened from, which Esc goes back to.
    private(set) var theatreReturn = TheatreScreen.home

    func toggleTheatre() {
        if isTheatreActive { exitTheatre() } else { enterTheatre() }
    }

    /// Theatre Mode opens on the section matching the tab on screen.
    func enterTheatre() {
        theatreScreen = TheatreScreen(selectedTab)
        theatrePath = []
        isTheatreActive = true
    }

    func exitTheatre() {
        isTheatreActive = false
        theatrePath = []
    }

    /// Picks a tab, or in Theatre Mode its matching section, as ⌘1 to ⌘4 and ⌘F do.
    func select(_ tab: AppTab) {
        if isTheatreActive {
            theatreScreen = TheatreScreen(tab)
        } else {
            selectedTab = tab
        }
    }

    /// Opens a page in Theatre Mode, over the section the stage was opened from if it's showing.
    func showTheatrePage(_ page: TheatrePage) {
        if theatreScreen == .stage { theatreScreen = theatreReturn }
        theatrePath.append(page)
    }

    /// Opens Settings in Theatre Mode, leaving the stage if it's showing, unless it's already
    /// the page on top.
    func showTheatreSettings() {
        if theatreScreen == .stage { theatreScreen = theatreReturn }
        if theatrePath.last != .settings { theatrePath.append(.settings) }
    }

    /// Whether Theatre Mode's Settings is the page on screen.
    var isTheatreSettingsShowing: Bool {
        theatreScreen != .stage && theatrePath.last == .settings
    }

    /// Esc in Theatre Mode: off the stage, back a page, back Home, then out.
    func theatreGoBack() {
        if theatreScreen == .stage {
            theatreScreen = theatreReturn
        } else if !theatrePath.isEmpty {
            theatrePath.removeLast()
        } else if theatreScreen != .home {
            theatreScreen = .home
        } else {
            exitTheatre()
        }
    }

    func path(for tab: AppTab) -> Binding<NavigationPath> {
        Binding(
            get: { self.paths[tab] ?? NavigationPath() },
            set: { self.paths[tab] = $0 }
        )
    }

    func addToPlaylist(_ tracks: [Track]) {
        guard !tracks.isEmpty else { return }
        pendingPlaylistAddition = PlaylistAddition(tracks: tracks)
    }

    /// Opens the album `track` is from in the tab on screen, or over Theatre Mode.
    func showAlbum(for track: Track) {
        show(.album(track))
    }

    /// Opens an album picked from an artist's page. `track` is the song the artist was opened from,
    /// which decides how the album plays.
    func showAlbum(id: String, openedFrom track: Track) {
        show(.catalogAlbum(id: id, openedFrom: track))
    }

    /// Opens the artist of `track` in the tab on screen, or over Theatre Mode.
    func showArtist(for track: Track) {
        show(.artist(track))
    }

    private func show(_ page: CatalogPage) {
        if isTheatreActive {
            showTheatrePage(.catalog(page))
        } else {
            paths[selectedTab, default: NavigationPath()].append(page)
        }
    }
}

/// Theatre Mode's sections, the tabs of the usual window plus the stage with the song playing.
enum TheatreScreen: Hashable, CaseIterable {
    case home
    case discover
    case playlists
    case recents
    case search
    case stage

    /// The section showing what `tab` shows.
    init(_ tab: AppTab) {
        switch tab {
        case .home: self = .home
        case .discover: self = .discover
        case .playlists, .playlist: self = .playlists
        case .recents: self = .recents
        case .search: self = .search
        }
    }
}

/// A page opened over a Theatre Mode section.
enum TheatrePage: Hashable {
    /// An album or artist, as "Go to Album" and "Go to Artist" open them.
    case catalog(CatalogPage)
    case playlist(Playlist)
    case genre(MusicGenre)
    /// The whole of the service's chart.
    case chart
    /// Every song recently added to the user's playlists.
    case recentlyAdded
    /// All of an artist's songs, from Top Songs' See All.
    case artistSongs(Artist, openedFrom: Track)
    /// Settings, inside Theatre Mode rather than in a window of its own.
    case settings
}

struct PlaylistAddition: Identifiable {
    let id = UUID()
    let tracks: [Track]
}

/// A catalog page, opened from a song.
enum CatalogPage: Hashable {
    /// The album a song is from.
    case album(Track)
    /// An album by its catalog ID, and the song its artist was opened from.
    case catalogAlbum(id: String, openedFrom: Track)
    case artist(Track)
}

enum AppTab: Hashable {
    case home
    case discover
    case playlists
    case recents
    case search
    /// One of the user's playlists, listed by name in the sidebar on the Mac and iPad.
    case playlist(Playlist.ID)
}

enum StorageKey {
    static let hasCompletedOnboarding = "hasCompletedOnboarding"
    static let lyricsOffsets = "lyricsOffsets"
    static let wordByWordLyrics = "experimental.wordByWordLyrics"
    static let musicService = "musicService"
    static let youtubeBackgroundPlay = "experimental.youtubeBackgroundPlay"
    static let downloads = "experimental.downloads"
    static let youtubeMatches = "youtubeMatches"
    static let songVersions = "songVersions"
    static let playerVolume = "playerVolume"
    static let sidePanelMode = "sidePanelMode"
    static let autoplay = "autoplay"
    static let appAccent = "appAccent"
}

extension View {
    func appEnvironment(_ environment: AppEnvironment) -> some View {
        self
            .environment(environment.auth)
            .environment(environment.api)
            #if os(iOS)
            .environment(environment.appleMusic)
            #endif
            .environment(environment.hub)
            .environment(environment.library)
            .environment(environment.player)
            .environment(environment.lyrics)
            .environment(environment.catalogBrowser)
            .environment(environment.likes)
            .environment(environment.downloads)
            .environment(environment.router)
            .environment(environment.search)
            .environment(environment.homeFeed)
            .modelContainer(environment.modelContainer)
    }
}

/// A tab's navigation stack, kept in `AppRouter.paths` so "Go to Album" and "Go to Artist" can
/// open pages in it. On the Mac the window's detail column holds the one navigation stack (see
/// `MacWindowContent`), so a tab's page is just its root there.
struct TabNavigationStack<Root: View>: View {
    let tab: AppTab
    @ViewBuilder let root: Root
    @Environment(AppRouter.self) private var router

    init(_ tab: AppTab, @ViewBuilder root: () -> Root) {
        self.tab = tab
        self.root = root()
    }

    var body: some View {
        #if os(iOS)
        NavigationStack(path: router.path(for: tab)) {
            root
        }
        #else
        root
        #endif
    }
}
