package com.nerijus.cadence.desktop.browser

import com.jetbrains.cef.JCefAppConfig
import org.cef.CefApp
import org.cef.CefSettings
import org.cef.handler.CefAppHandlerAdapter
import java.io.File
import java.util.concurrent.CompletableFuture

/**
 * The one Chromium the app runs, from the JetBrains Runtime's JCEF. It draws offscreen only:
 * pages hand their frames to Compose, which places, clips and blurs them like any other image.
 */
object Chromium {
    private val ready = CompletableFuture<CefApp>()

    /** Starts Chromium. Call first thing in `main`, before any window opens. */
    fun start() {
        val config = JCefAppConfig.getInstance()
        val args = (config.appArgsAsList + extraSwitches).toTypedArray()
        CefApp.startup(args)

        CefApp.addAppHandler(object : CefAppHandlerAdapter(args) {
            override fun onContextInitialized() {
                CefApp.getInstance().registerSchemeHandlerFactory("https", PlayerPage.HOST, PlayerPage.SchemeHandlerFactory)
                ready.complete(CefApp.getInstance())
            }
        })

        val settings: CefSettings = config.cefSettings.apply {
            windowless_rendering_enabled = true
            // Sign-ins and YouTube's consent live here between launches.
            cache_path = cacheDirectory().absolutePath
            persist_session_cookies = true
            log_severity = CefSettings.LogSeverity.LOGSEVERITY_WARNING
        }
        CefApp.getInstance(args, settings, null)
    }

    /** Chromium, once it can make browsers. */
    fun whenReady(): CompletableFuture<CefApp> = ready

    fun shutDown() {
        CefApp.getInstanceIfAny()?.dispose()
    }

    private val extraSwitches = listOf(
        // The app starts each song itself, as the iPhone app's player does.
        "--autoplay-policy=no-user-gesture-required",
        // HardwareMediaKeyHandling would put each playing page in Windows' media controls, as
        // YouTube's embed, with its video's title and no next or previous: Cadence shows its own.
        "--disable-features=SpareRendererForSitePerProcess,HardwareMediaKeyHandling",
    )

    private fun cacheDirectory(): File {
        val base = System.getenv("LOCALAPPDATA")?.let(::File)
            ?: File(System.getProperty("user.home"), "Library/Caches").takeIf { it.isDirectory }
            ?: File(System.getProperty("user.home"), ".cache")
        return base.resolve("Cadence/Chromium").apply { mkdirs() }
    }
}
