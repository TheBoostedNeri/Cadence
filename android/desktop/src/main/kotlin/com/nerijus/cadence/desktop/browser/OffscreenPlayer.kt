package com.nerijus.cadence.desktop.browser

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableDoubleStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.ImageBitmap
import org.cef.CefApp
import org.cef.CefClient
import org.cef.CefSettings
import org.cef.browser.CefBrowser
import org.cef.browser.CefRendering
import org.cef.handler.CefDisplayHandlerAdapter
import javax.swing.SwingUtilities

/**
 * YouTube's IFrame player in an offscreen Chromium browser. Every frame Chromium paints arrives
 * as pixels and becomes [frame], an image Compose draws wherever, however big and through
 * whatever effects it likes. Nothing native sits over the window.
 *
 * Everything here that Compose reads is set on the Swing thread, Compose's main thread.
 */
class OffscreenPlayer(app: CefApp) {
    private val frames = OffscreenFrames()

    /** The latest frame, or null before the first. */
    val frame: ImageBitmap? get() = frames.frame

    var isReady by mutableStateOf(false)
        private set
    var state by mutableIntStateOf(-1)
        private set
    var currentTime by mutableDoubleStateOf(0.0)
        private set
    var duration by mutableDoubleStateOf(0.0)
        private set
    var error: String? by mutableStateOf(null)
        private set

    /** Frames Chromium painted in the last second, and how long copying the last one took. */
    val framesPerSecond: Int get() = frames.framesPerSecond
    val copyMillis: Double get() = frames.copyMillis
    val frameSize: String get() = frames.frameSize

    val isPlaying get() = state == STATE_PLAYING || state == STATE_BUFFERING

    private val client: CefClient = app.createClient()
    private val browser: CefBrowser

    init {
        client.addDisplayHandler(object : CefDisplayHandlerAdapter() {
            override fun onConsoleMessage(
                browser: CefBrowser?,
                level: CefSettings.LogSeverity?,
                message: String?,
                source: String?,
                line: Int,
            ): Boolean {
                val text = message ?: return false
                if (!text.startsWith(PlayerPage.MESSAGE_PREFIX)) return false
                val json = text.removePrefix(PlayerPage.MESSAGE_PREFIX)
                SwingUtilities.invokeLater { receive(json) }
                return true
            }
        })
        browser = client.createBrowser(PlayerPage.URL, CefRendering.CefRenderingWithHandler(frames, null), false)
        browser.createImmediately()
    }

    // Commands

    fun load(videoId: String, autoplay: Boolean = true) {
        require(videoId.all { it.isLetterOrDigit() || it == '-' || it == '_' })
        val function = if (autoplay) "loadVideoById" else "cueVideoById"
        run("player.$function({ videoId: '$videoId', startSeconds: 0 });")
    }

    fun play() = run("player.playVideo();")
    fun pause() = run("player.pauseVideo();")
    fun togglePlayback() = if (isPlaying) pause() else play()

    /**
     * How big the page is, in pixels. Chromium paints the video at this size, so it should match
     * the size the video is drawn at on screen.
     */
    fun resize(widthPx: Int, heightPx: Int, scale: Double) {
        if (frames.setSize(widthPx, heightPx, scale)) browser.wasResized(widthPx, heightPx)
    }

    fun close() {
        browser.close(true)
        client.dispose()
    }

    private fun run(script: String) {
        if (isReady) browser.executeJavaScript(script, PlayerPage.URL, 0)
    }

    // Messages from the page

    private fun receive(json: String) {
        val event = Regex("\"event\":\"(\\w+)\"").find(json)?.groupValues?.get(1) ?: return
        val data = json.substringAfter("\"data\":").removeSuffix("}")
        when (event) {
            "ready" -> isReady = true
            "state" -> state = data.toIntOrNull() ?: state
            "progress" -> {
                currentTime = Regex("\"current\":([\\d.]+)").find(data)?.groupValues?.get(1)?.toDoubleOrNull() ?: currentTime
                duration = Regex("\"duration\":([\\d.]+)").find(data)?.groupValues?.get(1)?.toDoubleOrNull() ?: duration
            }
            "error" -> error = "YouTube error $data"
            "apiLoadFailed" -> error = "Couldn't load YouTube's player"
        }
    }

    companion object {
        const val STATE_PLAYING = 1
        const val STATE_BUFFERING = 3
    }
}
