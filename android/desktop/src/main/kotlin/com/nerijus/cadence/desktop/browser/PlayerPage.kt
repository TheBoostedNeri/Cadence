package com.nerijus.cadence.desktop.browser

import org.cef.browser.CefBrowser
import org.cef.browser.CefFrame
import org.cef.callback.CefCallback
import org.cef.callback.CefSchemeHandlerFactory
import org.cef.handler.CefResourceHandler
import org.cef.handler.CefResourceHandlerAdapter
import org.cef.misc.IntRef
import org.cef.misc.StringRef
import org.cef.network.CefRequest
import org.cef.network.CefResponse
import java.util.concurrent.ConcurrentHashMap

/**
 * The page that hosts YouTube's official IFrame player, the same page as the Android and iPhone
 * apps' PlayerBridge. Chromium loads it from `https://com.nerijus.cadence/`, which the app
 * serves itself, so YouTube sees the same origin and referrer as on Android.
 */
object PlayerPage {
    const val HOST = "com.nerijus.cadence"
    const val ORIGIN = "https://$HOST"
    const val URL = "$ORIGIN/player.html"

    /** What the page writes to the console to reach the app: `cadence:{json}`. */
    const val MESSAGE_PREFIX = "cadence:"

    private const val PROGRESS_INTERVAL_MS = 250

    val html: String = """
        <!DOCTYPE html>
        <html>
        <head>
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <style>
          html, body { margin: 0; padding: 0; width: 100%; height: 100%; background: #000; overflow: hidden; }
          #player { position: absolute; top: 0; left: 0; width: 100%; height: 100%; }
        </style>
        </head>
        <body>
        <div id="player"></div>
        <script>
          var player = null;
          var progressTimer = null;

          function post(event, data) {
            console.log('$MESSAGE_PREFIX' + JSON.stringify({ event: event, data: data }));
          }

          function postProgress() {
            if (!player || !player.getCurrentTime) { return; }
            post('progress', { current: player.getCurrentTime() || 0, duration: player.getDuration() || 0 });
          }

          function setProgressUpdates(enabled) {
            if (progressTimer) { clearInterval(progressTimer); progressTimer = null; }
            if (enabled) { progressTimer = setInterval(postProgress, $PROGRESS_INTERVAL_MS); }
          }

          function onYouTubeIframeAPIReady() {
            player = new YT.Player('player', {
              width: '100%',
              height: '100%',
              playerVars: {
                playsinline: 1,
                controls: 0,
                rel: 0,
                fs: 0,
                iv_load_policy: 3,
                origin: '$ORIGIN',
                widget_referrer: '$ORIGIN'
              },
              events: {
                onReady: function () { post('ready', null); },
                onStateChange: function (event) {
                  setProgressUpdates(event.data === YT.PlayerState.PLAYING);
                  postProgress();
                  post('state', event.data);
                },
                onError: function (event) { post('error', event.data); }
              }
            });
          }
        </script>
        <script src="https://www.youtube.com/iframe_api" onerror="post('apiLoadFailed', null)"></script>
        </body>
        </html>
    """.trimIndent()

    /** Pages the app serves under the host, by URL. */
    private val pages = ConcurrentHashMap<String, ByteArray>().apply { put(URL, html.toByteArray()) }

    /** Serves [html] at [url], which must be under [ORIGIN]. */
    fun serve(url: String, html: String) {
        require(url.startsWith("$ORIGIN/"))
        pages[url] = html.toByteArray()
    }

    /** Serves the pages at their URLs; everything else under the host is not found. */
    object SchemeHandlerFactory : CefSchemeHandlerFactory {
        override fun create(browser: CefBrowser?, frame: CefFrame?, schemeName: String?, request: CefRequest): CefResourceHandler =
            Page(pages[request.url.substringBefore('?')])
    }

    private class Page(private val body: ByteArray?) : CefResourceHandlerAdapter() {
        private var offset = 0

        override fun processRequest(request: CefRequest, callback: CefCallback): Boolean {
            callback.Continue()
            return true
        }

        override fun getResponseHeaders(response: CefResponse, responseLength: IntRef, redirectUrl: StringRef) {
            if (body == null) {
                response.status = 404
                responseLength.set(0)
                return
            }
            response.status = 200
            response.mimeType = "text/html"
            response.setHeaderByName("Content-Type", "text/html; charset=utf-8", true)
            responseLength.set(body.size)
        }

        override fun readResponse(dataOut: ByteArray, bytesToRead: Int, bytesRead: IntRef, callback: CefCallback): Boolean {
            val body = body ?: return false
            val count = minOf(bytesToRead, body.size - offset)
            if (count <= 0) {
                bytesRead.set(0)
                return false
            }
            System.arraycopy(body, offset, dataOut, 0, count)
            offset += count
            bytesRead.set(count)
            return true
        }
    }
}
