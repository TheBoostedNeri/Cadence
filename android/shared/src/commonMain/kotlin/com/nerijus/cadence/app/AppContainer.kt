package com.nerijus.cadence.app

import androidx.compose.runtime.staticCompositionLocalOf
import com.nerijus.cadence.auth.GoogleAccount
import com.nerijus.cadence.catalog.CatalogBrowser
import com.nerijus.cadence.catalog.SongVersions
import com.nerijus.cadence.catalog.YouTubeMatcher
import com.nerijus.cadence.config.AppConfig
import com.nerijus.cadence.downloads.DownloadStore
import com.nerijus.cadence.features.discover.DiscoverModel
import com.nerijus.cadence.features.home.HomeModel
import com.nerijus.cadence.features.search.SearchModel
import com.nerijus.cadence.library.LibraryStore
import com.nerijus.cadence.library.RecentsStore
import com.nerijus.cadence.library.YouTubeLikes
import com.nerijus.cadence.lyrics.LyricsService
import com.nerijus.cadence.network.YouTubeApiClient
import com.nerijus.cadence.playback.AudioFilePlayer
import com.nerijus.cadence.playback.PlayerController
import com.nerijus.cadence.playback.WebPlayer
import com.nerijus.cadence.storage.Storage
import com.nerijus.cadence.updates.AppUpdates
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.cancel

/**
 * The app's long-lived services and screen models, made once per window. Screens keep their
 * results while you switch tabs, so coming back doesn't spend quota again. Each platform
 * subclasses it with its own storage, sign-in and players.
 */
abstract class AppContainer(
    storage: Storage,
    val config: AppConfig,
    val auth: GoogleAccount,
    webPlayer: WebPlayer,
    audioFiles: AudioFilePlayer,
    appVersion: String,
) {
    val scope = MainScope()
    val settings = AppSettings(storage)
    val api = YouTubeApiClient(config, auth)
    val catalog = CatalogBrowser(config)
    private val matcher = YouTubeMatcher(storage, api)
    private val versions = SongVersions(storage, api)
    val library = LibraryStore(api, matcher)
    val likes = YouTubeLikes(api) { auth.isSignedIn }
    val recents = RecentsStore(storage, scope)
    val downloads = DownloadStore(storage, { settings.isDownloadsEnabled }, scope)
    val lyrics = LyricsService(storage, appVersion).apply {
        savedLyrics = downloads::savedLyrics
    }
    val router = Router()
    val player = PlayerController(config, settings, webPlayer, audioFiles).apply {
        onTrackStarted = recents::record
        matchYouTubeVideo = matcher::match
        findOtherVersion = versions::otherVersion
        findAutoplayTracks = catalog::autoplayTracks
        downloadedAudio = downloads::audioFile
        downloadedTrack = downloads::downloadedTrack
    }

    init {
        downloads.matchYouTubeVideo = matcher::match
        downloads.findLyrics = { track -> lyrics.lyrics(track, track.duration) }
    }

    val discover = DiscoverModel(api, scope)
    val search = SearchModel(api, scope)
    val home = HomeModel(api, library, scope)

    /** The app's own updates, where it installs them itself; null on Android. */
    open val updates: AppUpdates? get() = null

    /** Connects a Google account, in the platform's browser. */
    protected abstract suspend fun connectAccount()

    /** Connects a YouTube account. */
    suspend fun signIn() {
        connectAccount()
        library.reset()
    }

    suspend fun signOut() {
        auth.signOut()
        library.reset()
        home.reset()
    }

    open fun release() {
        scope.cancel()
        player.release()
    }
}

val LocalAppContainer = staticCompositionLocalOf<AppContainer> { error("No AppContainer provided") }
val LocalDownloads = staticCompositionLocalOf<DownloadStore> { error("No DownloadStore provided") }
val LocalPlayer = staticCompositionLocalOf<PlayerController> { error("No PlayerController provided") }
