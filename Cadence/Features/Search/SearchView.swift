import SwiftUI

struct SearchView: View {
    @Environment(ServiceHub.self) private var hub
    @Environment(PlayerController.self) private var player
    /// The query and results, kept while other tabs are open.
    @Environment(SearchSession.self) private var session
    /// Bumped by the Search key, which searches at once instead of after the typing pause.
    @State private var submitCount = 0
    @State private var handledSubmitCount = 0

    private var trimmedQuery: String {
        session.query.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    var body: some View {
        @Bindable var session = session

        TabNavigationStack(.search) {
            content
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background { Palette.backgroundGradient.ignoresSafeArea() }
                .navigationTitle("Search")
                .catalogPageDestinations()
                .toolbar {
                    // Earlier results stay on screen while the next ones load.
                    ToolbarItem(placement: .primaryAction) {
                        if session.isSearching && session.results.value != nil {
                            ProgressView()
                        }
                    }
                }
                .searchable(text: $session.query, prompt: Text("Songs, artists, music videos"))
                .onSubmit(of: .search) { submitCount += 1 }
                // Results follow the typing. YouTube search costs 100 quota units per request, so
                // it waits for a pause and a couple of characters, and earlier results are reused.
                .task(id: SearchRequest(query: trimmedQuery, service: hub.current, submitCount: submitCount)) {
                    let isSubmit = submitCount != handledSubmitCount
                    handledSubmitCount = submitCount
                    await search(trimmedQuery, waitsForPause: !isSubmit)
                }
        }
    }

    @ViewBuilder private var content: some View {
        switch session.results {
        case .idle:
            EmptyStateView(
                title: LocalizedStringKey(String(localized: "Search \(hub.current.name)")),
                systemImage: "magnifyingglass",
                message: "Find songs and artists. Results appear as you type."
            )
        case .loading:
            LoadingStateView("Searching…")
        case .failed(let error):
            ErrorStateView(error: error) {
                Task { await search(trimmedQuery, waitsForPause: false) }
            }
        case .loaded(let tracks) where tracks.isEmpty:
            ContentUnavailableView.search(text: session.resultsQuery)
        case .loaded(let tracks):
            TrackCollection(tracks, id: { index, _ in index }) { _, track in
                SongRow(for: track) {
                    // Results aren't a list to play through, so only the chosen song plays and
                    // nothing queues after it; Autoplay carries on from it when it's on.
                    player.play([track])
                } label: {
                    TrackRow(track: track, isCurrent: player.currentTrack?.id == track.id)
                }
            }
        }
    }

    private func search(_ text: String, waitsForPause: Bool) async {
        await session.search(text, in: hub, waitsForPause: waitsForPause)
    }
}

/// Search's query and results. They live with the app rather than the Search page, so they're
/// still there after visiting another tab (on the Mac, picking a sidebar row rebuilds the page).
@Observable
final class SearchSession {
    var query = ""
    var results: LoadState<[Track]> = .idle
    /// The query and service the results on screen belong to.
    var resultsQuery = ""
    var resultsService: MusicService?
    /// Earlier results, so going back to a query (or pressing Search after the live search) is free.
    var cache: [SearchKey: [Track]] = [:]
    /// True while a search is on its way, with earlier results possibly still on screen.
    private(set) var isSearching = false
    /// Counts searches started, so one abandoned for a newer search doesn't clear
    /// `isSearching` while the newer one is still loading.
    @ObservationIgnored private var searchesStarted = 0

    func show(_ tracks: [Track], for text: String, from service: MusicService) {
        results = .loaded(tracks)
        resultsQuery = text
        resultsService = service
    }

    func clearResults() {
        results = .idle
        resultsQuery = ""
    }

    /// Searches the selected service for `text`. Results follow the typing: YouTube search
    /// costs 100 quota units per request, so with `waitsForPause` it waits for a pause and a
    /// couple of characters, and earlier results are reused. Cancelling the calling task (the
    /// next keystroke) abandons it, so only the query typed last loads.
    func search(_ text: String, in hub: ServiceHub, waitsForPause: Bool) async {
        // Another service's results never stay on screen, even briefly.
        if resultsService != hub.current {
            clearResults()
        }
        guard text.count >= SearchPolicy.minimumQueryLength else {
            if text.isEmpty {
                clearResults()
            }
            return
        }
        let key = SearchKey(query: text.lowercased(), service: hub.current)
        if let cached = cache[key] {
            show(cached, for: text, from: key.service)
            return
        }
        if waitsForPause {
            do {
                try await Task.sleep(for: SearchPolicy.typingPause)
            } catch {
                return
            }
        }
        searchesStarted += 1
        let search = searchesStarted
        isSearching = true
        defer { if searchesStarted == search { isSearching = false } }
        let error = await refreshContent(Bindable(self).results) { try await hub.catalog.search(text) }
        guard !Task.isCancelled else { return }
        if let error {
            // The results still on screen belong to an earlier query, so show what went wrong.
            results = .failed(error)
        } else if let tracks = results.value {
            cache[key] = tracks
            resultsQuery = text
            resultsService = key.service
        }
    }
}

struct SearchKey: Hashable {
    let query: String
    let service: MusicService
}

private struct SearchRequest: Equatable {
    let query: String
    let service: MusicService
    let submitCount: Int
}

#Preview {
    SearchView()
        .appEnvironment(.preview())
}
