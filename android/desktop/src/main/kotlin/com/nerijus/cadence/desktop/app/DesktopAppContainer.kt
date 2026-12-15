package com.nerijus.cadence.desktop.app

import com.nerijus.cadence.app.AppContainer
import com.nerijus.cadence.config.AppConfig
import com.nerijus.cadence.desktop.browser.DesktopAudioPlayer
import com.nerijus.cadence.desktop.browser.DesktopWebPlayer
import com.nerijus.cadence.model.AppError
import com.nerijus.cadence.storage.DesktopStorage
import org.cef.CefApp
import java.util.Properties

/** The desktop app's container: settings and files under the user's app data, YouTube's player
 *  and downloaded songs in offscreen Chromium. Sign-in comes later. */
class DesktopAppContainer private constructor(
    storage: DesktopStorage,
    config: AppConfig,
    app: CefApp,
    appVersion: String,
    private val audio: DesktopAudioPlayer = DesktopAudioPlayer(app),
) : AppContainer(
    storage = storage,
    config = config,
    auth = NoGoogleAccount,
    webPlayer = DesktopWebPlayer(app),
    audioFiles = audio,
    appVersion = appVersion,
) {
    val artwork = DesktopArtworkLoader(storage.cacheDirectory.resolve("Artwork")).apply {
        localImage = downloads::artworkFile
    }

    override suspend fun connectAccount() = throw AppError.MissingClientId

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
            return DesktopAppContainer(DesktopStorage(), config, app, values.getProperty("VERSION", "dev"))
        }

        /** The Android app's ID, so YouTube sees the same player origin. */
        private const val APPLICATION_ID = "com.nerijus.cadence"
    }
}
