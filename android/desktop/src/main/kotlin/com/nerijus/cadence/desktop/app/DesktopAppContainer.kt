package com.nerijus.cadence.desktop.app

import com.nerijus.cadence.app.AppContainer
import com.nerijus.cadence.config.AppConfig
import com.nerijus.cadence.desktop.browser.DesktopAudioPlayer
import com.nerijus.cadence.desktop.browser.DesktopWebPlayer
import com.nerijus.cadence.auth.OAuthClient
import com.nerijus.cadence.desktop.auth.DesktopGoogleAuth
import com.nerijus.cadence.desktop.auth.FileTokenVault
import com.nerijus.cadence.desktop.updates.WindowsUpdater
import com.nerijus.cadence.storage.DesktopStorage
import com.nerijus.cadence.updates.AppUpdates
import org.cef.CefApp
import java.util.Properties

/** The desktop app's container: settings and files under the user's app data, YouTube's player
 *  and downloaded songs in offscreen Chromium, and Google sign-in in the user's browser. */
class DesktopAppContainer private constructor(
    storage: DesktopStorage,
    config: AppConfig,
    app: CefApp,
    appVersion: String,
    private val audio: DesktopAudioPlayer = DesktopAudioPlayer(app),
    /** The same account as [auth], with what only desktop sign-in does. */
    val googleAuth: DesktopGoogleAuth,
) : AppContainer(
    storage = storage,
    config = config,
    auth = googleAuth,
    webPlayer = DesktopWebPlayer(app),
    audioFiles = audio,
    appVersion = appVersion,
) {
    val artwork = DesktopArtworkLoader(storage.localDirectory.resolve("Caches/Artwork")).apply {
        localImage = downloads::artworkFile
    }

    /** Updates from the Windows releases on GitHub. */
    val updater = WindowsUpdater(appVersion, scope, storage.localDirectory.resolve("Updates"))

    override val updates: AppUpdates get() = updater

    override suspend fun connectAccount() = googleAuth.signIn()

    override fun release() {
        super.release()
        audio.release()
    }

    companion object {
        /** Makes the container once Chromium is ready, from the values the build wrote. */
        fun create(app: CefApp): DesktopAppContainer {
            val values = Properties().apply {
                DesktopAppContainer::class.java.getResourceAsStream("/cadence-config.properties")?.use { load(it) }
            }
            val config = AppConfig.from(
                youtubeApiKey = values.getProperty("YOUTUBE_API_KEY").orEmpty(),
                iosBundleIdentifier = values.getProperty("CADENCE_BUNDLE_IDENTIFIER").orEmpty(),
                applicationId = APPLICATION_ID,
                googleClientId = values.getProperty("GOOGLE_CLIENT_ID").orEmpty(),
            )
            val storage = DesktopStorage()
            val googleClient = values.getProperty("DESKTOP_GOOGLE_CLIENT_ID").orEmpty().trim().ifEmpty { null }?.let { id ->
                OAuthClient(id, values.getProperty("DESKTOP_GOOGLE_CLIENT_SECRET").orEmpty().trim().ifEmpty { null })
            }
            val googleAuth = DesktopGoogleAuth(googleClient, FileTokenVault(storage.localDirectory.resolve("Account/google-oauth.bin")))
            return DesktopAppContainer(storage, config, app, values.getProperty("VERSION", "dev"), googleAuth = googleAuth)
        }

        /** The Android app's ID, so YouTube sees the same player origin. */
        private const val APPLICATION_ID = "com.nerijus.cadence"
    }
}
