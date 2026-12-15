package com.nerijus.cadence.app

import android.app.Activity
import com.nerijus.cadence.BuildConfig
import com.nerijus.cadence.auth.GoogleAuthService
import com.nerijus.cadence.config.AppConfig
import com.nerijus.cadence.images.ImageLoader
import com.nerijus.cadence.playback.AndroidWebPlayer
import com.nerijus.cadence.playback.BackgroundPlayback
import com.nerijus.cadence.playback.LocalAudioPlayer
import com.nerijus.cadence.storage.AndroidStorage

/** The Android app's container: sign-in in a Custom Tab over [activity], YouTube's player in a
 *  WebView, downloads through `MediaPlayer`, and background playback's notification. */
class AndroidAppContainer private constructor(
    private val activity: Activity,
    config: AppConfig,
    /** The same account as [auth], with what only Android's sign-in does. */
    val googleAuth: GoogleAuthService,
) : AppContainer(
    storage = AndroidStorage(activity),
    config = config,
    auth = googleAuth,
    webPlayer = AndroidWebPlayer(activity, isDebuggable = BuildConfig.DEBUG),
    audioFiles = LocalAudioPlayer(activity),
    appVersion = BuildConfig.VERSION_NAME,
) {
    val imageLoader = ImageLoader(activity.applicationContext)
    val backgroundPlayback = BackgroundPlayback(activity.applicationContext, player, settings, imageLoader, scope)

    init {
        imageLoader.localImage = downloads::artworkFile
        settings.onAccentChosen = { accent -> showLauncherIcon(activity, accent) }
    }

    override suspend fun connectAccount() = googleAuth.signIn(activity)

    override fun release() {
        backgroundPlayback.release()
        super.release()
    }

    companion object {
        fun create(activity: Activity): AndroidAppContainer {
            val config = AppConfig.from(
                youtubeApiKey = BuildConfig.YOUTUBE_API_KEY,
                iosBundleIdentifier = BuildConfig.IOS_BUNDLE_IDENTIFIER,
                applicationId = BuildConfig.APPLICATION_ID,
                googleClientId = BuildConfig.GOOGLE_CLIENT_ID,
            )
            return AndroidAppContainer(activity, config, GoogleAuthService(activity.applicationContext, config))
        }
    }
}
