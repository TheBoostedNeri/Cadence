package com.nerijus.cadence.playback

import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import java.io.File

/**
 * Hosts YouTube's IFrame player page ([PlayerBridge.html]): a WebView on Android, an offscreen
 * Chromium on desktop. One lives as long as the app, so playback carries on as its surface moves.
 */
interface WebPlayer {
    /** Called on the main thread with each message the page posts. */
    var onMessage: (PlayerBridge.Message) -> Unit

    /** Called on the main thread when the page itself couldn't load. */
    var onPageFailed: () -> Unit

    /** With background play on, the page keeps playing while its window is hidden. */
    var keepsPlayingWhenHidden: Boolean

    /** Loads [html] as if it came from [baseUrl], which YouTube sees as the embedding origin. */
    fun loadPage(baseUrl: String, html: String)

    /** Runs [script] in the page. */
    fun evaluate(script: String)

    fun release()

    /** Shows the player here, moving it from wherever it was shown before. */
    @Composable
    fun Surface(modifier: Modifier)
}

/** Plays downloaded songs' audio files, outside YouTube's player. */
interface AudioFilePlayer {
    sealed interface Event {
        data class Status(val status: PlaybackStatus) : Event
        data class Progress(val current: Double, val duration: Double) : Event
        data object Ended : Event
    }

    /** Called on the main thread. */
    var onEvent: (Event) -> Unit

    fun load(file: File, startingAt: Double, autoplay: Boolean)
    fun play()
    fun pause()
    fun seek(seconds: Double)
    fun stop()
}
