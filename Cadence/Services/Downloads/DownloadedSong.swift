import Foundation
import SwiftData

/// A YouTube song saved on this device for offline listening. The audio and artwork live in
/// `DownloadPolicy.folderName`, named after the video; only file names are kept, since the app's
/// container path changes between installs and updates.
@Model
final class DownloadedSong {
    @Attribute(.unique) var videoID: String
    /// The song as it was downloaded, encoded as JSON, with its original artwork links.
    var trackData: Data
    /// For an album song: the Apple catalog song it was matched from, so the album's copy of the
    /// song shows as downloaded too.
    var appleCatalogID: String?
    var audioFileName: String
    var artworkFileName: String?
    var bytes: Int64
    var downloadedAt: Date
    /// Encoded `Lyrics`; nil when LRCLIB had none, or couldn't be reached while downloading.
    var lyricsData: Data?

    init(
        track: Track,
        audioFileName: String,
        artworkFileName: String?,
        bytes: Int64,
        lyrics: Lyrics?,
        downloadedAt: Date = .now
    ) {
        videoID = track.id
        trackData = (try? JSONEncoder().encode(track)) ?? Data()
        appleCatalogID = track.appleCatalogID
        self.audioFileName = audioFileName
        self.artworkFileName = artworkFileName
        self.bytes = bytes
        self.downloadedAt = downloadedAt
        lyricsData = lyrics.flatMap { try? JSONEncoder().encode($0) }
    }

    /// The song as it was downloaded; nil only if its saved data can't be read.
    var track: Track? {
        try? JSONDecoder().decode(Track.self, from: trackData)
    }

    var lyrics: Lyrics? {
        lyricsData.flatMap { try? JSONDecoder().decode(Lyrics.self, from: $0) }
    }
}
