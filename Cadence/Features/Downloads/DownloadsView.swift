import SwiftData
import SwiftUI

/// Pages of the library opened from the Playlists tab.
enum LibraryPage: Hashable {
    case downloads
}

/// Every downloaded song, newest first. It reads only what's saved on the device, so it works
/// with no connection, artwork included.
struct DownloadsView: View {
    @Environment(PlayerController.self) private var player
    @Environment(DownloadStore.self) private var downloads
    @Query(sort: \DownloadedSong.downloadedAt, order: .reverse) private var songs: [DownloadedSong]
    @State private var isConfirmingRemoveAll = false

    /// Each saved song with its playable copy; one whose saved data can't be read is left out.
    private var items: [(song: DownloadedSong, track: Track)] {
        songs.compactMap { song in downloads.playableTrack(for: song).map { (song, $0) } }
    }

    var body: some View {
        content
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background { Palette.backgroundGradient.ignoresSafeArea() }
            .navigationTitle("Downloads")
            .toolbar {
                if !songs.isEmpty {
                    ToolbarItem(placement: .primaryAction) {
                        Button("Remove All", role: .destructive) { isConfirmingRemoveAll = true }
                    }
                }
            }
            .confirmationDialog(
                "Remove all downloads?",
                isPresented: $isConfirmingRemoveAll,
                titleVisibility: .visible
            ) {
                Button("Remove All Downloads", role: .destructive) { downloads.removeAll() }
            } message: {
                Text("This deletes the saved songs from this device. Your playlists aren't affected.")
            }
    }

    @ViewBuilder private var content: some View {
        let items = items
        if items.isEmpty {
            EmptyStateView(
                title: "No Downloads",
                systemImage: "arrow.down.circle",
                message: "Choose Download from any YouTube song's ⋯ menu, or Download All on a playlist, to listen without a connection."
            )
        } else {
            let tracks = items.map(\.track)
            TrackCollection(items, id: { _, item in item.song.videoID }, onRemove: { downloads.remove($0.track) }) {
                VStack(spacing: Spacing.medium) {
                    PlayShuffleButtons { shuffled in
                        player.play(shuffled ? tracks.shuffled() : tracks)
                    }
                    Text(summary(count: items.count))
                        .font(Typography.footnote)
                        .foregroundStyle(Palette.textSecondary)
                }
                .padding(.vertical, Spacing.small)
            } row: { index, item in
                SongRow(
                    for: item.track,
                    removal: TrackRemoval(title: "Remove Download") { downloads.remove(item.track) }
                ) {
                    player.play(tracks, startingAt: index)
                } label: {
                    TrackRow(track: item.track, isCurrent: player.currentTrack?.id == item.song.videoID)
                }
            }
        }
    }

    private func summary(count: Int) -> String {
        let size = downloads.totalBytes.formatted(.byteCount(style: .file))
        return String(localized: "\(count) songs, \(size)")
    }
}

#Preview {
    NavigationStack {
        DownloadsView()
    }
    .appEnvironment(.preview())
}
