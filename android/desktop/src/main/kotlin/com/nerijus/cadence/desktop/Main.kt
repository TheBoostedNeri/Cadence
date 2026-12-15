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
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.application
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
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.window.WindowState
import com.nerijus.cadence.playback.PlayerController
import com.nerijus.cadence.storage.DesktopStorage
import com.nerijus.cadence.storage.KeyValueStore
import kotlinx.coroutines.FlowPreview
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.drop
import com.nerijus.cadence.desktop.windows.WindowsMediaControls
import javax.swing.SwingUtilities
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import com.nerijus.cadence.desktop.updates.WindowsUpdater
import com.nerijus.cadence.updates.UpdateState
import kotlinx.coroutines.delay
import kotlin.time.Duration.Companion.seconds

/** Starts Cadence. With `--theatre-spike`, starts the Theatre Mode test instead. */
fun main(args: Array<String>) {
    Chromium.start()
    val showsSpike = "--theatre-spike" in args
    val windowStore = DesktopStorage().keyValueStore("Window")
    application {
        var container by remember { mutableStateOf<DesktopAppContainer?>(null) }
        val windowState = remember { WindowPlacement.initialState(windowStore) }
        val placement = remember { PlacementKeeper(windowState, windowStore) }
        val quit = {
            placement.save()
            // The player's browser closes before Chromium does.
            container?.release()
            Chromium.shutDown()
            exitApplication()
        }
        Window(
            onCloseRequest = quit,
            title = "Cadence",
            icon = remember { useResource("icon/Cadence.svg") { loadSvgPainter(it, Density(1f)) } },
            state = windowState,
            // Keys nothing in the window took, such as a text field typing a space.
            onKeyEvent = { event ->
                !showsSpike && event.type == KeyEventType.KeyDown && handleKey(event.key, container)
            },
        ) {
            LaunchedEffect(placement) { placement.keepSaving() }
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
                    MediaControls(window.windowHandle, current.player)
                    LaunchedEffect(current) {
                        current.updater.onRestart = quit
                        current.updater.removeOldDownloads()
                        // A moment after opening, so the check doesn't hold up the first screen.
                        delay(5.seconds)
                        current.updater.checkQuietly()
                    }
                    Cadence(current)
                }
            }
        }
    }
}

/**
 * Escape goes back, as Android's Back does; Space plays or pauses, as in other players; and the
 * media keys work too if Windows passes them to the window rather than to [MediaControls].
 */
private fun handleKey(key: Key, container: DesktopAppContainer?): Boolean {
    if (key == Key.Escape) return DesktopBack.back()
    val player = container?.player?.takeIf { it.currentTrack != null } ?: return false
    when (key) {
        Key.Spacebar, Key.MediaPlayPause -> player.togglePlayPause()
        Key.MediaNext -> player.next()
        Key.MediaPrevious -> player.previous()
        else -> return false
    }
    return true
}

/** Saves the window's placement half a second after it settles, and when it closes. */
private class PlacementKeeper(private val state: WindowState, private val store: KeyValueStore) {
    private var last = WindowPlacement.load(store)

    fun save() {
        last = WindowPlacement.of(state, last)?.also { it.save(store) }
    }

    @OptIn(FlowPreview::class)
    suspend fun keepSaving() {
        snapshotFlow { Triple(state.placement, state.position, state.size) }
            .drop(1)
            .debounce(500)
            .collect { save() }
    }
}

/**
 * The song in Windows' media controls, which also bring the media keys here, wherever the focus
 * is, while Cadence is the player Windows last heard from.
 */
@Composable
private fun MediaControls(windowHandle: Long, player: PlayerController) {
    val controls = remember(windowHandle, player) {
        WindowsMediaControls.create(windowHandle) { button ->
            SwingUtilities.invokeLater {
                when (button) {
                    WindowsMediaControls.Button.Play -> player.resume()
                    WindowsMediaControls.Button.Pause, WindowsMediaControls.Button.Stop -> player.pause()
                    WindowsMediaControls.Button.Next -> player.next()
                    WindowsMediaControls.Button.Previous -> player.previous()
                }
            }
        }
    }
    DisposableEffect(controls) { onDispose { controls?.release() } }
    val nowPlaying = player.currentTrack?.let { track ->
        WindowsMediaControls.NowPlaying(
            title = track.title,
            artist = track.artist,
            artworkUrl = track.largeArtworkUrl ?: track.artworkUrl,
            isPlaying = player.isPlaying,
            hasNext = player.hasNext,
            hasPrevious = player.hasPrevious,
        )
    }
    LaunchedEffect(controls, nowPlaying) { controls?.show(nowPlaying) }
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
            UpdatePrompt(container.updater)
        }
    }
}

/** Asks once a launch, when the check at launch finds a newer version. Settings has it after. */
@Composable
private fun UpdatePrompt(updater: WindowsUpdater) {
    var hasAsked by remember { mutableStateOf(false) }
    val available = updater.state as? UpdateState.Available
    if (available == null || hasAsked) return
    AlertDialog(
        onDismissRequest = { hasAsked = true },
        title = { Text("Cadence ${available.version} is available") },
        text = {
            Text(
                if (available.canInstall) {
                    "You have ${updater.currentVersion}. Cadence closes to install it and opens again."
                } else {
                    "You have ${updater.currentVersion}. Download the new version from its release page."
                },
            )
        },
        confirmButton = {
            TextButton(onClick = {
                hasAsked = true
                updater.install()
            }) { Text(if (available.canInstall) "Install and Restart" else "Download") }
        },
        dismissButton = { TextButton(onClick = { hasAsked = true }) { Text("Later") } },
    )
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
