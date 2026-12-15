package com.nerijus.cadence.playback

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import android.os.Handler
import android.os.Looper
import android.view.View
import android.webkit.JavascriptInterface
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.core.graphics.createBitmap

/** YouTube's IFrame player in one long-lived WebView. */
class AndroidWebPlayer(context: Context, isDebuggable: Boolean) : WebPlayer {
    override var onMessage: (PlayerBridge.Message) -> Unit = {}
    override var onPageFailed: () -> Unit = {}

    private val mainThread = Handler(Looper.getMainLooper())
    val webView: PlayerWebView = createWebView(context)

    init {
        WebView.setWebContentsDebuggingEnabled(isDebuggable)
    }

    override var keepsPlayingWhenHidden: Boolean
        get() = webView.keepsPlayingWhenHidden
        set(keepsPlaying) {
            webView.keepsPlayingWhenHidden = keepsPlaying
        }

    override fun loadPage(baseUrl: String, html: String) {
        webView.loadDataWithBaseURL(baseUrl, html, "text/html", "utf-8", null)
    }

    override fun evaluate(script: String) {
        webView.evaluateJavascript(script, null)
    }

    override fun release() {
        webView.destroy()
    }

    @Composable
    override fun Surface(modifier: Modifier) {
        YouTubePlayerHost(webView, modifier)
    }

    @SuppressLint("SetJavaScriptEnabled")
    private fun createWebView(context: Context) = PlayerWebView(context).apply {
        setBackgroundColor(Color.BLACK)
        isVerticalScrollBarEnabled = false
        isHorizontalScrollBarEnabled = false
        settings.javaScriptEnabled = true
        settings.domStorageEnabled = true
        settings.mediaPlaybackRequiresUserGesture = false
        addJavascriptInterface(PageMessages(), PlayerBridge.INTERFACE_NAME)
        webViewClient = PageClient()
        webChromeClient = ChromeClient()
    }

    /** Receives the page's messages on WebView's own thread and hands them to the main thread. */
    private inner class PageMessages {
        @JavascriptInterface
        fun post(json: String) {
            val message = PlayerBridge.Message.parse(json) ?: return
            mainThread.post { onMessage(message) }
        }
    }

    private inner class PageClient : WebViewClient() {
        /** The player page never navigates; YouTube's links stay inside YouTube. */
        override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest) = request.isForMainFrame

        override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
            if (request.isForMainFrame) onPageFailed()
        }
    }

    private class ChromeClient : WebChromeClient() {
        /** Without this, WebView shows a grey play symbol over the video before it starts. */
        override fun getDefaultVideoPoster(): Bitmap = createBitmap(1, 1)
    }
}

/** The player's web view. With background play on, it never learns that its window went away,
 *  so the page isn't hidden and YouTube's player keeps playing with the app in the background. */
class PlayerWebView(context: Context) : WebView(context) {
    var keepsPlayingWhenHidden = false

    override fun onWindowVisibilityChanged(visibility: Int) {
        if (keepsPlayingWhenHidden && visibility != View.VISIBLE) return
        super.onWindowVisibilityChanged(visibility)
    }
}
