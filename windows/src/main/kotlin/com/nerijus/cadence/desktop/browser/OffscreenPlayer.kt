package com.nerijus.cadence.desktop.browser

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableDoubleStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asComposeImageBitmap
import org.cef.CefApp
import org.cef.CefClient
import org.cef.CefSettings
import org.cef.browser.CefBrowser
import org.cef.browser.CefRendering
import org.cef.callback.CefDragData
import org.cef.handler.CefDisplayHandlerAdapter
import org.cef.handler.CefRenderHandler
import org.cef.handler.CefScreenInfo
import org.jetbrains.skia.Bitmap
import org.jetbrains.skia.ColorAlphaType
import org.jetbrains.skia.ColorType
import org.jetbrains.skia.ImageInfo
import java.awt.Point
import java.awt.Rectangle
import java.nio.ByteBuffer
import javax.swing.SwingUtilities
import kotlin.math.roundToInt

/**
 * YouTube's IFrame player in an offscreen Chromium browser. Every frame Chromium paints arrives
 * as pixels and becomes [frame], an image Compose draws wherever, however big and through
 * whatever effects it likes. Nothing native sits over the window.
 *
 * Everything here that Compose reads is set on the Swing thread, Compose's main thread.
 */
class OffscreenPlayer(app: CefApp) {
    /** The latest frame, or null before the first. */
    var frame: ImageBitmap? by mutableStateOf(null)
        private set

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
    var framesPerSecond by mutableIntStateOf(0)
        private set
    var copyMillis by mutableDoubleStateOf(0.0)
        private set
    var frameSize by mutableStateOf("–")
        private set

    val isPlaying get() = state == STATE_PLAYING || state == STATE_BUFFERING

    private val client: CefClient = app.createClient()
    private val renderer = Renderer()
    private val browser: CefBrowser

    /** Bitmaps Compose may still be drawing; the oldest is closed as each new frame arrives. */
    private val shown = ArrayDeque<Bitmap>()
    private var framesThisSecond = 0
    private var secondStarted = System.nanoTime()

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
        browser = client.createBrowser(PlayerPage.URL, CefRendering.CefRenderingWithHandler(renderer, null), false)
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
        if (renderer.setSize(widthPx, heightPx, scale)) browser.wasResized(widthPx, heightPx)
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

    // Frames

    private fun show(bitmap: Bitmap, millis: Double, width: Int, height: Int) {
        frame = bitmap.asComposeImageBitmap()
        shown.addLast(bitmap)
        // Two frames back is no longer on screen or in any recording Compose still holds.
        while (shown.size > 3) shown.removeFirst().close()
        copyMillis = millis
        frameSize = "$width×$height"
        framesThisSecond++
        val now = System.nanoTime()
        if (now - secondStarted >= 1_000_000_000L) {
            framesPerSecond = framesThisSecond
            framesThisSecond = 0
            secondStarted = now
        }
    }

    private inner class Renderer : CefRenderHandler {
        @Volatile private var widthPx = 640
        @Volatile private var heightPx = 360
        @Volatile private var scale = 1.0
        private var pixels = ByteArray(0)

        fun setSize(width: Int, height: Int, scale: Double): Boolean {
            if (width == widthPx && height == heightPx && scale == this.scale) return false
            widthPx = width.coerceAtLeast(1)
            heightPx = height.coerceAtLeast(1)
            this.scale = scale
            return true
        }

        override fun getViewRect(browser: CefBrowser?): Rectangle =
            Rectangle(0, 0, (widthPx / scale).roundToInt(), (heightPx / scale).roundToInt())

        override fun getScreenInfo(browser: CefBrowser?, screenInfo: CefScreenInfo): Boolean {
            val rect = getViewRect(browser)
            screenInfo.Set(scale, 32, 8, false, rect, rect)
            return true
        }

        override fun getScreenPoint(browser: CefBrowser?, viewPoint: Point): Point = viewPoint
        override fun getDeviceScaleFactor(browser: CefBrowser?): Double = scale
        override fun onPopupShow(browser: CefBrowser?, show: Boolean) = Unit
        override fun onPopupSize(browser: CefBrowser?, size: Rectangle?) = Unit
        override fun onCursorChange(browser: CefBrowser?, cursorType: Int): Boolean = true
        override fun startDragging(browser: CefBrowser?, dragData: CefDragData?, mask: Int, x: Int, y: Int): Boolean = false
        override fun updateDragCursor(browser: CefBrowser?, operation: Int) = Unit

        override fun onPaint(
            browser: CefBrowser?,
            popup: Boolean,
            dirtyRects: Array<out Rectangle>?,
            buffer: ByteBuffer,
            width: Int,
            height: Int,
        ) {
            if (popup) return
            val started = System.nanoTime()
            val byteCount = width * height * 4
            if (pixels.size != byteCount) pixels = ByteArray(byteCount)
            buffer.duplicate().apply { rewind() }.get(pixels, 0, byteCount)
            // Chromium paints premultiplied BGRA, which Skia takes as it is.
            val bitmap = Bitmap()
            bitmap.allocPixels(ImageInfo(width, height, ColorType.BGRA_8888, ColorAlphaType.PREMUL))
            bitmap.installPixels(pixels)
            bitmap.setImmutable()
            val millis = (System.nanoTime() - started) / 1_000_000.0
            SwingUtilities.invokeLater { show(bitmap, millis, width, height) }
        }
    }

    companion object {
        const val STATE_PLAYING = 1
        const val STATE_BUFFERING = 3
    }
}
