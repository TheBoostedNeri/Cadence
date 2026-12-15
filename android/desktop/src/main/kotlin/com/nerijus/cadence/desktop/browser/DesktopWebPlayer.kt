package com.nerijus.cadence.desktop.browser

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.IntSize
import com.nerijus.cadence.playback.PlayerBridge
import com.nerijus.cadence.playback.WebPlayer
import org.cef.CefApp
import org.cef.CefClient
import org.cef.CefSettings
import org.cef.browser.CefBrowser
import org.cef.browser.CefFrame
import org.cef.browser.CefRendering
import org.cef.handler.CefDisplayHandlerAdapter
import org.cef.handler.CefLoadHandler
import org.cef.handler.CefLoadHandlerAdapter
import javax.swing.SwingUtilities
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.nerijus.cadence.platform.DesktopVolume
import kotlin.math.roundToInt

/**
 * YouTube's IFrame player, the same [PlayerBridge] page as Android's, in an offscreen Chromium
 * browser. Its frames are drawn by [Surface] like any other image. The page reaches the app
 * through the console: a script ahead of the page's own turns `CadencePlayer.post(json)` into
 * `console.log("cadence:" + json)`.
 */
class DesktopWebPlayer(app: CefApp) : WebPlayer {
    override var onMessage: (PlayerBridge.Message) -> Unit = {}
    override var onPageFailed: () -> Unit = {}

    /** Offscreen, the page is never hidden, so it keeps playing whatever this says. */
    override var keepsPlayingWhenHidden = false

    private val frames = OffscreenFrames()
    private val client: CefClient = app.createClient()
    private var browser: CefBrowser? = null
    private var pageUrl = PlayerPage.URL

    /** The surfaces on screen, in the order they appeared. The newest shows the video. */
    private val surfaces = mutableStateListOf<Any>()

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
                val message = PlayerBridge.Message.parse(text.removePrefix(PlayerPage.MESSAGE_PREFIX)) ?: return true
                SwingUtilities.invokeLater {
                    // The page's player is new on each load, at full volume.
                    if (message == PlayerBridge.Message.Ready) applyVolume(DesktopVolume.level)
                    onMessage(message)
                }
                return true
            }
        })
        client.addLoadHandler(object : CefLoadHandlerAdapter() {
            override fun onLoadError(
                browser: CefBrowser?,
                frame: CefFrame?,
                errorCode: CefLoadHandler.ErrorCode?,
                errorText: String?,
                failedUrl: String?,
            ) {
                if (frame?.isMain == true && errorCode != CefLoadHandler.ErrorCode.ERR_ABORTED) {
                    SwingUtilities.invokeLater { onPageFailed() }
                }
            }
        })
    }

    private var hasVolume = false

    /** Sets YouTube's player to [level] of full volume, once it has a player. */
    private fun applyVolume(level: Float) {
        val percent = (level * 100).roundToInt()
        browser?.executeJavaScript("if (window.player && player.setVolume) { player.setVolume($percent); }", pageUrl, 0)
    }

    override fun loadPage(baseUrl: String, html: String) {
        if (!hasVolume) {
            hasVolume = true
            DesktopVolume.observe(::applyVolume)
        }
        pageUrl = "${baseUrl.trimEnd('/')}/$PAGE_NAME"
        PlayerPage.serve(pageUrl, withConsoleBridge(html))
        val current = browser
        if (current == null) {
            browser = client.createBrowser(pageUrl, CefRendering.CefRenderingWithHandler(frames, null), false)
                .also { it.createImmediately() }
        } else {
            current.loadURL(pageUrl)
        }
    }

    override fun evaluate(script: String) {
        browser?.executeJavaScript(script, pageUrl, 0)
    }

    override fun release() {
        browser?.close(true)
        browser = null
        client.dispose()
    }

    @Composable
    override fun Surface(modifier: Modifier) {
        val token = remember { Any() }
        DisposableEffect(token) {
            surfaces.add(token)
            onDispose { surfaces.remove(token) }
        }
        val isShowing = surfaces.lastOrNull() === token
        val density = LocalDensity.current.density
        var surfaceSize by remember { mutableStateOf(IntSize.Zero) }
        // Also when this becomes the newest again, as when Now Playing closes over the hidden spot.
        LaunchedEffect(isShowing, surfaceSize, density) {
            if (isShowing && surfaceSize != IntSize.Zero) resize(surfaceSize, density)
        }
        Box(
            modifier
                .background(Color.Black)
                .onSizeChanged { surfaceSize = it }
                .drawBehind {
                    val frame = frames.frame ?: return@drawBehind
                    if (!isShowing) return@drawBehind
                    drawImage(
                        frame,
                        dstSize = IntSize(size.width.toInt(), size.height.toInt()),
                        filterQuality = FilterQuality.Medium,
                    )
                },
        )
    }

    /** Chromium paints the page at the size it's shown, so the video is drawn one to one. */
    private fun resize(size: IntSize, scale: Float) {
        if (frames.setSize(size.width, size.height, scale.toDouble())) browser?.wasResized(size.width, size.height)
    }

    private companion object {
        const val PAGE_NAME = "cadence-player.html"

        fun withConsoleBridge(html: String): String {
            val bridge = "<script>window.${PlayerBridge.INTERFACE_NAME} = { post: function (json) { " +
                "console.log('${PlayerPage.MESSAGE_PREFIX}' + json); } };</script>"
            return html.replaceFirst("<head>", "<head>\n$bridge")
        }
    }
}
