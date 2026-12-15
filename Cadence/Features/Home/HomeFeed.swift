import SwiftUI

/// Home's shelves, loaded once and shared: by Home itself and, on the Mac, by Theatre Mode,
/// which opens with them already in place. Each shelf loads and fails on its own, so one
/// problem never blanks the whole screen. Switching services clears them.
@Observable
final class HomeFeed {
    private(set) var liked: LoadState<[Track]> = .idle
    private(set) var subscriptionUploads: LoadState<[Track]> = .idle
    private(set) var recentlyAdded: LoadState<[AddedTrack]> = .idle
    private(set) var trending: LoadState<[Track]> = .idle
    private(set) var firstName: String?
    /// A refresh that failed over content already on screen, for Home's alert.
    var refreshError: AppError?

    /// The service the shelves were loaded from.
    @ObservationIgnored private var loadedService: MusicService?
    @ObservationIgnored private let hub: ServiceHub
    @ObservationIgnored private let library: LibraryStore

    init(hub: ServiceHub, library: LibraryStore) {
        self.hub = hub
        self.library = library
    }

    /// The songs the hero offers, and why.
    struct Feature {
        let eyebrow: LocalizedStringKey
        let tracks: [Track]
    }

    func supports(_ capability: CatalogCapabilities) -> Bool {
        hub.catalog.capabilities.contains(capability)
    }

    /// The most recently played song (recorded the moment it starts) followed by the ones
    /// before it, else a liked song, else the top of the charts.
    func hero(recentTracks: [Track]) -> Feature? {
        if !recentTracks.isEmpty {
            return Feature(eyebrow: "Pick Up Where You Left Off", tracks: recentTracks)
        }
        if hub.catalog.isConnected, let liked = liked.value, !liked.isEmpty {
            return Feature(eyebrow: "From Your Liked Music", tracks: liked)
        }
        if let trending = trending.value, !trending.isEmpty {
            return Feature(eyebrow: "Trending Now", tracks: trending)
        }
        return nil
    }

    /// Whether a song for the hero may still arrive, so it holds its place instead of popping in.
    var isHeroPending: Bool {
        (hub.catalog.isConnected && supports(.likedSongs) && Self.isPending(liked)) || Self.isPending(trending)
    }

    /// The songs played lately on the current service, newest first. `plays` is newest first.
    func recentTracks(from plays: [RecentPlay]) -> [Track] {
        Array(
            plays
                .lazy
                .filter { $0.source == self.hub.current.rawValue }
                .prefix(HomeContent.recentsLimit)
                .map(\.track)
        )
    }

    /// The songs played most often lately on the current service.
    func onRepeatTracks(from plays: [RecentPlay]) -> [Track] {
        plays
            .filter { $0.source == hub.current.rawValue && $0.playCount >= HomeContent.onRepeatMinPlays }
            .sorted { $0.playCount > $1.playCount }
            .prefix(Layout.songColumnsShown)
            .map(\.track)
    }

    static func isPending<Value>(_ state: LoadState<Value>) -> Bool {
        switch state {
        case .idle, .loading: true
        case .loaded, .failed: false
        }
    }

    // MARK: Loading

    func load(force: Bool) async {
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

    func loadLiked(force: Bool) async {
        guard supports(.likedSongs), force || liked.value == nil else { return }
        let hub = hub
        if let error = await refreshContent(Bindable(self).liked, operation: { try await hub.catalog.likedSongs() }) {
            refreshError = error
        }
    }

    func loadSubscriptionUploads(force: Bool) async {
        guard supports(.newFromSubscriptions), force || subscriptionUploads.value == nil else { return }
        let hub = hub
        if let error = await refreshContent(Bindable(self).subscriptionUploads, operation: { try await hub.catalog.newFromSubscriptions() }) {
            refreshError = error
        }
    }

    func loadPlaylists(force: Bool) async {
        guard force || library.playlists.value == nil else { return }
        await library.loadPlaylists()
    }

    func loadRecentlyAdded(force: Bool) async {
        guard supports(.recentlyAdded), force || recentlyAdded.value == nil else { return }
        // A playlist problem already shows on the playlists shelf, so this one just stays hidden.
        let playlists = library.playlists.value ?? []
        guard hub.current == .appleMusic || !playlists.isEmpty else {
            recentlyAdded = .loaded([])
            return
        }
        let hub = hub
        if let error = await refreshContent(Bindable(self).recentlyAdded, operation: { try await hub.catalog.recentlyAdded(to: playlists) }) {
            refreshError = error
        }
    }

    func loadTrending(force: Bool) async {
        guard force || trending.value == nil else { return }
        let hub = hub
        // Signed in, the chart is a bonus shelf: a failed refresh stays quiet.
        let error = await refreshContent(Bindable(self).trending, operation: { try await hub.catalog.trending() })
        if let error, !hub.catalog.isConnected {
            refreshError = error
        }
    }

    private func loadFirstName(force: Bool) async {
        guard force || firstName == nil else { return }
        firstName = await hub.catalog.profileName()
    }
}
