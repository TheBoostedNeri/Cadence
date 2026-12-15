import SwiftUI

/// Download, Cancel or Remove Download for a song's menu, while Downloads is on in Settings.
struct DownloadMenuItems: View {
    let track: Track
    @Environment(DownloadStore.self) private var downloads
    @AppStorage(StorageKey.downloads) private var isDownloadsEnabled = false

    var body: some View {
        if isDownloadsEnabled && downloads.canDownload(track) {
            switch downloads.state(for: track) {
            case .none:
                Button("Download", systemImage: "arrow.down.circle") {
                    downloads.download([track])
                }
            case .failed:
                Button("Try Download Again", systemImage: "arrow.clockwise.circle") {
                    downloads.download([track])
                }
            case .queued:
                Button("Cancel Download", systemImage: "xmark.circle") {
                    downloads.cancel(track)
                }
            case .downloading(let fraction):
                Button("Downloading… \(fraction.formatted(.percent.precision(.fractionLength(0))))", systemImage: "arrow.down.circle.dotted") {}
                    .disabled(true)
            case .downloaded:
                Button("Remove Download", systemImage: "trash", role: .destructive) {
                    downloads.remove(track)
                }
            }
        }
    }
}

/// Shows beside a song row's duration whether the song is downloaded or on its way.
struct DownloadBadge: View {
    let track: Track
    @Environment(DownloadStore.self) private var downloads
    @AppStorage(StorageKey.downloads) private var isDownloadsEnabled = false

    var body: some View {
        if isDownloadsEnabled && downloads.canDownload(track) {
            badge(for: downloads.state(for: track))
        }
    }

    @ViewBuilder private func badge(for state: DownloadState) -> some View {
        switch state {
        case .none:
            EmptyView()
        case .queued:
            symbol("clock", color: Palette.textSecondary)
                .accessibilityLabel("Waiting to Download")
        case .downloading(let fraction):
            DownloadRing(fraction: fraction)
                .accessibilityLabel("Downloading")
                .accessibilityValue(fraction.formatted(.percent.precision(.fractionLength(0))))
        case .downloaded:
            symbol("arrow.down.circle.fill", color: Palette.textSecondary)
                .accessibilityLabel("Downloaded")
        case .failed:
            symbol("exclamationmark.circle", color: Palette.warning)
                .accessibilityLabel("Download Failed")
        }
    }

    private func symbol(_ name: String, color: Color) -> some View {
        Image(systemName: name)
            .resizable()
            .scaledToFit()
            .frame(width: IconSize.downloadBadge, height: IconSize.downloadBadge)
            .foregroundStyle(color)
    }
}

/// A ring that fills as a song downloads.
private struct DownloadRing: View {
    let fraction: Double

    var body: some View {
        ZStack {
            Circle()
                .stroke(Palette.textSecondary.opacity(0.3), lineWidth: IconSize.downloadRingWidth)
            Circle()
                .trim(from: 0, to: fraction)
                .stroke(Palette.brand, style: StrokeStyle(lineWidth: IconSize.downloadRingWidth, lineCap: .round))
                .rotationEffect(.degrees(-90))
        }
        .frame(width: IconSize.downloadBadge, height: IconSize.downloadBadge)
        .animation(Motion.quick, value: fraction)
    }
}

/// Download Playlist, or Remove Downloads once every song is saved, for a list of songs.
struct DownloadListMenuItems: View {
    let tracks: [Track]
    @Environment(DownloadStore.self) private var downloads
    @AppStorage(StorageKey.downloads) private var isDownloadsEnabled = false

    private var downloadable: [Track] { tracks.filter(downloads.canDownload) }

    var body: some View {
        if isDownloadsEnabled && !downloadable.isEmpty {
            if downloadable.allSatisfy({ downloads.state(for: $0) == .downloaded }) {
                Button("Remove Downloads", systemImage: "trash", role: .destructive) {
                    downloads.remove(downloadable)
                }
            } else {
                Button("Download All", systemImage: "arrow.down.circle") {
                    downloads.download(downloadable)
                }
            }
        }
    }
}
