package com.nerijus.cadence.desktop

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.application
import androidx.compose.ui.window.rememberWindowState
import com.nerijus.cadence.app.CadenceApp
import com.nerijus.cadence.app.LocalAppContainer
import com.nerijus.cadence.app.LocalAppScope
import com.nerijus.cadence.app.LocalDownloads
import com.nerijus.cadence.app.LocalPlayer
import com.nerijus.cadence.designsystem.CadenceTheme
import com.nerijus.cadence.desktop.app.DesktopAppContainer
import com.nerijus.cadence.desktop.browser.Chromium
import com.nerijus.cadence.desktop.browser.OffscreenPlayer
import com.nerijus.cadence.desktop.spike.TheatreSpike
import com.nerijus.cadence.images.LocalArtworkLoader
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.future.await
import kotlinx.coroutines.withContext
import org.cef.CefApp
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.type
import com.nerijus.cadence.platform.DesktopBack
import java.awt.AWTEvent
import java.awt.Toolkit
import java.awt.event.AWTEventListener
import java.awt.event.MouseEvent
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.ui.res.loadSvgPainter
import androidx.compose.ui.res.useResource
import androidx.compose.ui.unit.Density

/** Starts Cadence. With `--theatre-spike`, starts the Theatre Mode test instead. */
fun main(args: Array<String>) {
    Chromium.start()
    val showsSpike = "--theatre-spike" in args
    application {
        var container by remember { mutableStateOf<DesktopAppContainer?>(null) }
        Window(
            onCloseRequest = {
                // The player's browser closes before Chromium does.
                container?.release()
                Chromium.shutDown()
                exitApplication()
            },
            title = "Cadence",
            icon = remember { useResource("icon/Cadence.svg") { loadSvgPainter(it, Density(1f)) } },
            state = rememberWindowState(width = 1360.dp, height = 860.dp),
            // Escape goes back, as Android's Back does, when nothing else took it.
            onKeyEvent = { event ->
                !showsSpike && event.type == KeyEventType.KeyDown && event.key == Key.Escape && DesktopBack.back()
            },
        ) {
            if (!showsSpike) MouseBackButton()
            // The title bar matches the app: always dark in the spike, as the system is in the app.
            val isDark = showsSpike || isSystemInDarkTheme()
            LaunchedEffect(isDark) { WindowsTitleBar.setDark(window.windowHandle, isDark) }
            var app by remember { mutableStateOf<CefApp?>(null) }
            LaunchedEffect(Unit) {
                app = withContext(Dispatchers.IO) { Chromium.whenReady().await() }
            }
            val ready = app
            when {
                ready == null -> Box(Modifier.fillMaxSize().background(Color.Black))
                showsSpike -> Spike(ready)
                else -> {
                    val current = container ?: remember { DesktopAppContainer.create(ready) }.also { container = it }
                    Cadence(current)
                }
            }
        }
    }
}

@Composable
private fun Cadence(container: DesktopAppContainer) {
    CompositionLocalProvider(
        LocalAppContainer provides container,
        LocalAppScope provides container.scope,
        LocalArtworkLoader provides container.artwork,
        LocalPlayer provides container.player,
        LocalDownloads provides container.downloads,
    ) {
        CadenceTheme(accent = container.settings.accent) {
            CadenceApp()
        }
    }
}

/** The mouse's back button goes back too. */
@Composable
private fun MouseBackButton() {
    DisposableEffect(Unit) {
        val listener = AWTEventListener { event ->
            if (event is MouseEvent && event.id == MouseEvent.MOUSE_PRESSED && event.button == MOUSE_BACK_BUTTON) {
                DesktopBack.back()
            }
        }
        Toolkit.getDefaultToolkit().addAWTEventListener(listener, AWTEvent.MOUSE_EVENT_MASK)
        onDispose { Toolkit.getDefaultToolkit().removeAWTEventListener(listener) }
    }
}

/** Java numbers the side buttons 4 (back) and 5 (forward). */
private const val MOUSE_BACK_BUTTON = 4

@Composable
private fun Spike(app: CefApp) {
    val player = remember { OffscreenPlayer(app) }
    DisposableEffect(player) { onDispose { player.close() } }
    TheatreSpike(player)
}
