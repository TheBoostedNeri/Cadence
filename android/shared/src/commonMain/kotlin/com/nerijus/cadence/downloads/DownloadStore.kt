package com.nerijus.cadence.downloads

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.nerijus.cadence.config.DownloadPolicy
import com.nerijus.cadence.config.HttpStatus
import com.nerijus.cadence.config.NetworkPolicy
import com.nerijus.cadence.lyrics.Lyrics
import com.nerijus.cadence.model.AppError
import com.nerijus.cadence.model.PlaybackFailure
import com.nerijus.cadence.model.Track
import com.nerijus.cadence.storage.Storage
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import com.nerijus.cadence.platform.downloadExtension

sealed interface DownloadState {
    data object None : DownloadState
    data object Queued : DownloadState
    /** 0 to 1. */
    data class Downloading(val progress: Double) : DownloadState
    data object Downloaded : DownloadState
    data class Failed(val error: AppError) : DownloadState
}

/**
 * Experimental, unofficial downloads of YouTube songs for offline listening, like the iPhone
 * app's. Songs download one at a time; each keeps its audio, artwork and lyrics in the app's
 * private files, listed in a small JSON file. Already-downloaded songs keep playing even when
 * NewPipeExtractor can no longer read YouTube.
 */
class DownloadStore(storage: Storage, private val isDownloadsEnabled: () -> Boolean, private val scope: CoroutineScope) {
    private val directory = File(storage.filesDirectory, DownloadPolicy.DIRECTORY)
    private val listFile = File(storage.filesDirectory, DownloadPolicy.LIST_FILE)
    /** One write at a time, in order, so an older snapshot never lands after a newer one. */
    private val writer = Dispatchers.IO.limitedParallelism(1)

    /** Every downloaded song, newest first. */
    var songs by mutableStateOf(load())
        private set
    /** Songs waiting or downloading, and failures, by the ID the song had when it was queued. */
    private val activity = mutableStateMapOf<String, DownloadState>()
    /** The latest failure, for the error dialog. */
    var failure by mutableStateOf<AppError?>(null)

    /** Finds the YouTube video for a song from Apple's catalog. */
    var matchYouTubeVideo: (suspend (Track) -> Track)? = null
    /** Finds a song's lyrics, to keep with the download. */
    var findLyrics: (suspend (Track) -> Lyrics?)? = null

    private val queue = ArrayDeque<Track>()
    private var worker: Job? = null
    private var current: Pair<String, Job>? = null

    /** Artwork URLs mapped to their saved files, read by the image loader off the main thread. */
    @Volatile private var artworkFiles: Map<String, File> = artworkMap(songs)

    val isEnabled: Boolean get() = isDownloadsEnabled()

    val totalBytes: Long get() = songs.sumOf { it.bytes }

    // Lookups

    /** Whether `track` can be downloaded: any YouTube or catalog song, not a live stream. */
    fun canDownload(track: Track): Boolean = isEnabled && track.duration != null

    fun state(track: Track): DownloadState =
        activity[track.id] ?: if (downloadedSong(track) != null) DownloadState.Downloaded else DownloadState.None

    /** The downloaded copy of `track`, whether it's the video or a catalog song matched to it. */
    fun downloadedSong(track: Track): DownloadedSong? = songs.firstOrNull { song ->
        song.track.id == track.id || (track.appleCatalogId != null && song.track.appleCatalogId == track.appleCatalogId)
    }

    /** The audio file for a video, while downloads are on. */
    fun audioFile(videoId: String): File? {
        if (!isEnabled) return null
        val song = songs.firstOrNull { it.track.id == videoId } ?: return null
        return File(directory, song.audioFileName).takeIf(File::isFile)
    }

    /** The video a catalog song was downloaded as, so it plays offline without matching again. */
    fun downloadedTrack(track: Track): Track? = if (isEnabled) downloadedSong(track)?.track else null

    fun savedLyrics(videoId: String): Lyrics? = songs.firstOrNull { it.track.id == videoId }?.lyrics

    fun artworkFile(url: String): File? = artworkFiles[url]?.takeIf(File::isFile)

    // Downloading

    fun download(tracks: List<Track>) {
        tracks.filter { canDownload(it) && state(it).let { state -> state is DownloadState.None || state is DownloadState.Failed } }
            .forEach { track ->
                activity[track.id] = DownloadState.Queued
                queue.addLast(track)
            }
        if (worker?.isActive != true) worker = scope.launch { work() }
    }

    fun download(track: Track) = download(listOf(track))

    fun cancel(track: Track) {
        queue.removeAll { it.id == track.id }
        activity.remove(track.id)
        current?.takeIf { it.first == track.id }?.second?.cancel()
    }

    fun remove(tracks: List<Track>) {
        tracks.forEach(::cancel)
        val removed = tracks.mapNotNull(::downloadedSong).toSet()
        if (removed.isEmpty()) return
        songs = songs - removed
        save()
        deleteFiles(removed)
    }

    fun remove(track: Track) = remove(listOf(track))

    fun removeAll() {
        queue.toList().forEach(::cancel)
        current?.second?.cancel()
        songs = emptyList()
        activity.clear()
        artworkFiles = emptyMap()
        save()
        scope.launch(writer) { directory.deleteRecursively() }
    }

    private suspend fun work() {
        while (true) {
            val track = queue.removeFirstOrNull() ?: return
            val job = scope.launch { downloadNow(track) }
            current = track.id to job
            job.join()
            current = null
        }
    }

    private suspend fun downloadNow(track: Track) {
        try {
            val video = if (track.needsYouTubeMatch) {
                val match = matchYouTubeVideo ?: throw AppError.Playback(PlaybackFailure.NoYouTubeMatch)
                match(track)
            } else {
                track
            }
            activity[track.id] = DownloadState.Downloading(0.0)
            directory.mkdirs()
            val streamUrl = AudioStreamResolver.audioStream(video.id)
            val partial = File(directory, "${video.id}.${DownloadPolicy.PARTIAL_EXTENSION}")
            val bytes = AudioStreamResolver.fetch(streamUrl, partial) { fraction ->
                scope.launch { if (activity.containsKey(track.id)) activity[track.id] = DownloadState.Downloading(fraction) }
            }
            val audio = File(directory, "${video.id}.$downloadExtension")
            withContext(Dispatchers.IO) {
                audio.delete()
                if (!partial.renameTo(audio)) throw AppError.Download("Cadence couldn't save the song.")
            }
            val artwork = saveArtwork(video)
            val lyrics = runCatching { findLyrics?.invoke(video) }.getOrNull()
            val song = DownloadedSong(
                track = video,
                audioFileName = audio.name,
                artworkFileName = artwork?.name,
                bytes = bytes,
                downloadedAtMillis = System.currentTimeMillis(),
                lyrics = lyrics,
            )
            songs = listOf(song) + songs.filterNot { it.track.id == video.id }
            artworkFiles = artworkMap(songs)
            save()
            activity.remove(track.id)
        } catch (error: CancellationException) {
            activity.remove(track.id)
            withContext(Dispatchers.IO) {
                directory.listFiles { file -> file.extension == DownloadPolicy.PARTIAL_EXTENSION }?.forEach(File::delete)
            }
            throw error
        } catch (error: Exception) {
            val appError = AppError.from(error)
            activity[track.id] = DownloadState.Failed(appError)
            failure = appError
        }
    }

    /** The song's large artwork, so it shows offline. Optional: a song saves without it. */
    private suspend fun saveArtwork(track: Track): File? = withContext(Dispatchers.IO) {
        val url = track.largeArtworkUrl ?: track.artworkUrl ?: return@withContext null
        runCatching {
            val connection = URL(url).openConnection() as HttpURLConnection
            try {
                connection.connectTimeout = NetworkPolicy.CONNECT_TIMEOUT_MILLIS
                connection.readTimeout = NetworkPolicy.READ_TIMEOUT_MILLIS
                connection.useCaches = true
                check(connection.responseCode in HttpStatus.success)
                val file = File(directory, "${track.id}.${DownloadPolicy.ARTWORK_EXTENSION}")
                connection.inputStream.use { input -> file.outputStream().use { input.copyTo(it) } }
                file
            } finally {
                connection.disconnect()
            }
        }.getOrNull()
    }

    private fun artworkMap(songs: List<DownloadedSong>): Map<String, File> = buildMap {
        songs.forEach { song ->
            val file = song.artworkFileName?.let { File(directory, it) } ?: return@forEach
            listOfNotNull(song.track.artworkUrl, song.track.largeArtworkUrl).forEach { put(it, file) }
        }
    }

    // Saving

    private fun deleteFiles(removed: Set<DownloadedSong>) {
        artworkFiles = artworkMap(songs)
        scope.launch(writer) {
            removed.forEach { song ->
                File(directory, song.audioFileName).delete()
                song.artworkFileName?.let { File(directory, it).delete() }
            }
        }
    }

    private fun save() {
        val snapshot = songs
        scope.launch(writer) {
            runCatching { listFile.writeText(JSONArray(snapshot.map(DownloadedSong::toJson)).toString()) }
        }
    }

    private fun load(): List<DownloadedSong> = runCatching {
        val array = JSONArray(listFile.readText())
        (0 until array.length()).mapNotNull { array.optJSONObject(it)?.let(DownloadedSong::fromJson) }
    }.getOrDefault(emptyList())
}
