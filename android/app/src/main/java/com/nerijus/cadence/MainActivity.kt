package com.nerijus.cadence

import android.content.Intent
import android.content.res.Configuration
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.addCallback
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.CompositionLocalProvider
import com.nerijus.cadence.app.AndroidAppContainer
import com.nerijus.cadence.app.CadenceApp
import com.nerijus.cadence.app.LocalAppContainer
import com.nerijus.cadence.app.LocalAppScope
import com.nerijus.cadence.app.LocalDownloads
import com.nerijus.cadence.app.LocalPlayer
import com.nerijus.cadence.designsystem.CadenceTheme
import com.nerijus.cadence.images.LocalArtworkLoader

class MainActivity : ComponentActivity() {
    // Rotation and resizing don't recreate the activity (see the manifest), so the player and
    // the song keep going.
    private lateinit var container: AndroidAppContainer

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        container = AndroidAppContainer.create(this)
        // Back on a tab's first page leaves the app running, as Android 12 and later do, so
        // background play carries on. Pages' own Back handlers, added later, come first.
        onBackPressedDispatcher.addCallback(this) { moveTaskToBack(true) }
        // Content runs under the status and navigation bars, like the iPhone app's full-bleed pages.
        enableEdgeToEdge()
        setContent {
            CompositionLocalProvider(
                LocalAppContainer provides container,
                LocalAppScope provides container.scope,
                LocalArtworkLoader provides container.imageLoader.artwork,
                LocalPlayer provides container.player,
                LocalDownloads provides container.downloads,
            ) {
                CadenceTheme(accent = container.settings.accent) {
                    CadenceApp()
                }
            }
        }
    }

    /** Google's sign-in comes back here, through the redirect this activity claims. */
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        intent.data?.let(container.googleAuth::handleRedirect)
    }

    override fun onResume() {
        super.onResume()
        container.googleAuth.handleAppResumed()
    }

    /** Switching between light and dark doesn't recreate the activity either, so the system bar
     *  icons are matched to the new appearance here. */
    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        enableEdgeToEdge()
    }

    override fun onStart() {
        super.onStart()
        container.backgroundPlayback.isAppVisible = true
        container.player.handleAppForegrounded()
    }

    /** YouTube's player may not play while the app is off screen, unless background play is on. */
    override fun onStop() {
        super.onStop()
        container.backgroundPlayback.isAppVisible = false
        container.player.handleAppBackgrounded()
    }

    override fun onDestroy() {
        container.release()
        super.onDestroy()
    }
}
