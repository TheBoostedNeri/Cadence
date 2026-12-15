package com.nerijus.cadence.desktop.browser

import com.nerijus.cadence.model.AppError
import com.nerijus.cadence.platform.DesktopVolume
import com.nerijus.cadence.playback.AudioFilePlayer
import com.nerijus.cadence.playback.AudioFilePlayer.Event
import com.nerijus.cadence.playback.PlaybackStatus
import org.cef.CefApp
import org.cef.CefClient
import org.cef.CefSettings
import org.cef.browser.CefBrowser
import org.cef.browser.CefFrame
import org.cef.browser.CefRendering
import org.cef.handler.CefDisplayHandlerAdapter
import org.cef.handler.CefLoadHandlerAdapter
import org.json.JSONObject
import java.io.File
import java.util.UUID
import javax.swing.SwingUtilities

/**
 * Plays downloaded songs in an `<audio>` element, in a small offscreen Chromium page of its own,
 * so desktop needs no audio library besides the Chromium it already has. The files are served
 * from the app's own origin, with byte ranges for seeking.
 */
class DesktopAudioPlayer(app: CefApp) : AudioFilePlayer {
    override var onEvent: (Event) -> Unit = {}

    private val client: CefClient = app.createClient()
    private val browser: CefBrowser
    private var isPageLoaded = false
    /** Scripts sent before the page had loaded, run once it has. */
    private val waiting = mutableListOf<String>()
    /** Each load gets its own URL, so a late event from the last file is told apart. */
    private var currentUrl: String? = null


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
                if (!text.startsWith(MESSAGE_PREFIX)) return false
                val body = runCatching { JSONObject(text.removePrefix(MESSAGE_PREFIX)) }.getOrNull() ?: return true
                SwingUtilities.invokeLater { receive(body) }
                return true
            }
        })
        client.addLoadHandler(object : CefLoadHandlerAdapter() {
            override fun onLoadEnd(browser: CefBrowser?, frame: CefFrame?, httpStatusCode: Int) {
                if (frame?.isMain != true) return
                SwingUtilities.invokeLater {
                    isPageLoaded = true
                    waiting.forEach(::execute)
                    waiting.clear()
                }
            }
        })
        PlayerPage.serve(PAGE_URL, PAGE)
        // Nothing is shown, but offscreen Chromium still needs somewhere to paint.
        val frames = OffscreenFrames().apply { setSize(1, 1, 1.0) }
        browser = client.createBrowser(PAGE_URL, CefRendering.CefRenderingWithHandler(frames, null), false)
        browser.createImmediately()
        DesktopVolume.observe { level -> run("audio.volume = $level;") }
    }

    override fun load(file: File, startingAt: Double, autoplay: Boolean) {
        val url = "${PlayerPage.ORIGIN}/audio/${UUID.randomUUID()}.${file.extension}"
        PlayerPage.serve(url, file)
        currentUrl = url
        onEvent(Event.Status(PlaybackStatus.Loading))
        run("load(${JSONObject.quote(url)}, $startingAt, $autoplay);")
    }

    override fun play() = run("audio.play();")
    override fun pause() = run("audio.pause();")
    override fun seek(seconds: Double) = run("audio.currentTime = $seconds;")

    override fun stop() {
        currentUrl = null
        run("unload();")
    }

    fun release() {
        browser.close(true)
        client.dispose()
    }

    private fun run(script: String) {
        if (isPageLoaded) execute(script) else waiting += script
    }

    private fun execute(script: String) = browser.executeJavaScript(script, PAGE_URL, 0)

    private fun receive(body: JSONObject) {
        val event = body.optString("event")
        if (event == "codecs") {
            // Downloads are saved as Opus in WebM on desktop, since this Chromium has no AAC.
            println("Cadence audio: AAC ${body.optBoolean("aac")}, Opus ${body.optBoolean("opus")}")
            return
        }
        // Events from a file that has since been replaced or stopped.
        if (body.optString("src") != currentUrl) return
        when (event) {
            "playing" -> onEvent(Event.Status(PlaybackStatus.Playing))
            "paused" -> onEvent(Event.Status(PlaybackStatus.Paused))
            "waiting" -> onEvent(Event.Status(PlaybackStatus.Buffering))
            "progress" -> onEvent(Event.Progress(body.optDouble("current", 0.0), body.optDouble("duration", 0.0)))
            "ended" -> onEvent(Event.Ended)
            "error" -> {
                currentUrl = null
                onEvent(Event.Status(PlaybackStatus.Failed(unplayable)))
            }
        }
    }

    private companion object {
        const val MESSAGE_PREFIX = "cadence-audio:"
        const val PAGE_URL = "${PlayerPage.ORIGIN}/cadence-audio.html"
        val unplayable = AppError.Download("This download can't be played. Remove it and download the song again.")

        /** Reports the audio element's events, and its position four times a second while playing. */
        val PAGE = """
            <!DOCTYPE html>
            <html>
            <body>
            <audio id="audio" preload="auto"></audio>
            <script>
              var audio = document.getElementById('audio');
              var progressTimer = null;
              var startAt = 0;

              function post(event, extra) {
                var body = Object.assign({ event: event, src: audio.getAttribute('src') }, extra || {});
                console.log('$MESSAGE_PREFIX' + JSON.stringify(body));
              }
              function postProgress() {
                post('progress', { current: audio.currentTime || 0, duration: isFinite(audio.duration) ? audio.duration : 0 });
              }
              function load(src, startingAt, autoplay) {
                startAt = startingAt;
                audio.autoplay = autoplay;
                audio.src = src;
                audio.load();
              }
              function unload() {
                audio.pause();
                audio.removeAttribute('src');
                audio.load();
              }

              audio.addEventListener('loadedmetadata', function () {
                if (startAt > 0) { audio.currentTime = startAt; }
                postProgress();
                if (!audio.autoplay) { post('paused'); }
              });
              audio.addEventListener('playing', function () {
                if (!progressTimer) { progressTimer = setInterval(postProgress, 250); }
                post('playing');
              });
              audio.addEventListener('pause', function () {
                clearInterval(progressTimer); progressTimer = null;
                if (!audio.ended && audio.getAttribute('src')) { postProgress(); post('paused'); }
              });
              audio.addEventListener('waiting', function () { post('waiting'); });
              audio.addEventListener('seeked', postProgress);
              audio.addEventListener('ended', function () {
                clearInterval(progressTimer); progressTimer = null;
                post('ended');
              });
              audio.addEventListener('error', function () {
                if (audio.getAttribute('src')) { post('error'); }
              });

              console.log('$MESSAGE_PREFIX' + JSON.stringify({
                event: 'codecs',
                aac: audio.canPlayType('audio/mp4; codecs="mp4a.40.2"') !== '',
                opus: audio.canPlayType('audio/webm; codecs="opus"') !== ''
              }));
            </script>
            </body>
            </html>
        """.trimIndent()
    }
}
