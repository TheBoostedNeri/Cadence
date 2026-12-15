package com.nerijus.cadence.desktop

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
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
import com.nerijus.cadence.desktop.browser.Chromium
import com.nerijus.cadence.desktop.browser.OffscreenPlayer
import com.nerijus.cadence.desktop.spike.TheatreSpike
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.future.await
import kotlinx.coroutines.withContext

fun main() {
    Chromium.start()
    application {
        Window(
            onCloseRequest = {
                Chromium.shutDown()
                exitApplication()
            },
            title = "Cadence",
            state = rememberWindowState(width = 1360.dp, height = 860.dp),
        ) {
            var player by remember { mutableStateOf<OffscreenPlayer?>(null) }
            LaunchedEffect(Unit) {
                val app = withContext(Dispatchers.IO) { Chromium.whenReady().await() }
                player = OffscreenPlayer(app)
            }
            DisposableEffect(Unit) { onDispose { player?.close() } }
            val current = player
            if (current != null) {
                TheatreSpike(current)
            } else {
                Box(Modifier.fillMaxSize().background(Color.Black))
            }
        }
    }
}
