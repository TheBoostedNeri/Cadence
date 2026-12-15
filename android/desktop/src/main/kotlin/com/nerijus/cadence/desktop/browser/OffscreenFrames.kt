package com.nerijus.cadence.desktop.browser

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableDoubleStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asComposeImageBitmap
import org.cef.browser.CefBrowser
import org.cef.callback.CefDragData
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
 * An offscreen browser's paints, as images Compose draws wherever, however big and through
 * whatever effects it likes. Nothing native sits over the window. What Compose reads is set on
 * the Swing thread, Compose's main thread.
 */
class OffscreenFrames : CefRenderHandler {
    /** The latest frame, or null before the first. */
    var frame: ImageBitmap? by mutableStateOf(null)
        private set

    /** Frames Chromium painted in the last second, and how long copying the last one took. */
    var framesPerSecond by mutableIntStateOf(0)
        private set
    var copyMillis by mutableDoubleStateOf(0.0)
        private set
    var frameSize by mutableStateOf("–")
        private set

    @Volatile private var widthPx = 640
    @Volatile private var heightPx = 360
    @Volatile private var scale = 1.0
    private var pixels = ByteArray(0)

    /** Bitmaps Compose may still be drawing; the oldest is closed as each new frame arrives. */
    private val shown = ArrayDeque<Bitmap>()
    private var framesThisSecond = 0
    private var secondStarted = System.nanoTime()

    /** Sets the page's size in pixels. Returns whether it changed, and the browser must hear of it. */
    fun setSize(width: Int, height: Int, scale: Double): Boolean {
        val newWidth = width.coerceAtLeast(1)
        val newHeight = height.coerceAtLeast(1)
        if (newWidth == widthPx && newHeight == heightPx && scale == this.scale) return false
        widthPx = newWidth
        heightPx = newHeight
        this.scale = scale
        return true
    }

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

    override fun getViewRect(browser: CefBrowser?): Rectangle =
        Rectangle(0, 0, (widthPx / scale).roundToInt().coerceAtLeast(1), (heightPx / scale).roundToInt().coerceAtLeast(1))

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
