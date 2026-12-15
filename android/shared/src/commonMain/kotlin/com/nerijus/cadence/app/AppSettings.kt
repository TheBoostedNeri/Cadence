package com.nerijus.cadence.app

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.nerijus.cadence.designsystem.AppAccent
import com.nerijus.cadence.storage.Storage

/** The user's settings, kept in the `settings` store. */
class AppSettings(storage: Storage) {
    private val store = storage.keyValueStore("settings")

    private var backgroundPlay by mutableStateOf(store.getBoolean(BACKGROUND_PLAY_KEY, false))
    private var downloads by mutableStateOf(store.getBoolean(DOWNLOADS_KEY, false))
    private var onboardingDone by mutableStateOf(store.getBoolean(ONBOARDING_KEY, false))
    private var chosenAccent by mutableStateOf(
        AppAccent.entries.firstOrNull { it.name.equals(store.getString(ACCENT_KEY), ignoreCase = true) }
            ?: AppAccent.Purple,
    )

    /** Called after the accent changes, for what each platform does besides, such as Android's
     *  launcher icon. */
    var onAccentChosen: (AppAccent) -> Unit = {}

    var isBackgroundPlayEnabled: Boolean
        get() = backgroundPlay
        set(enabled) {
            backgroundPlay = enabled
            store.putBoolean(BACKGROUND_PLAY_KEY, enabled)
        }

    var isDownloadsEnabled: Boolean
        get() = downloads
        set(enabled) {
            downloads = enabled
            store.putBoolean(DOWNLOADS_KEY, enabled)
        }

    var hasCompletedOnboarding: Boolean
        get() = onboardingDone
        set(done) {
            onboardingDone = done
            store.putBoolean(ONBOARDING_KEY, done)
        }

    var isAutoplayEnabled: Boolean
        get() = store.getBoolean(AUTOPLAY_KEY, false)
        set(enabled) = store.putBoolean(AUTOPLAY_KEY, enabled)

    val accent: AppAccent get() = chosenAccent

    fun chooseAccent(accent: AppAccent) {
        chosenAccent = accent
        store.putString(ACCENT_KEY, accent.name.lowercase())
        onAccentChosen(accent)
    }

    private companion object {
        const val BACKGROUND_PLAY_KEY = "experimental.youtubeBackgroundPlay"
        const val DOWNLOADS_KEY = "experimental.downloads"
        const val ONBOARDING_KEY = "hasCompletedOnboarding"
        const val AUTOPLAY_KEY = "autoplay"
        const val ACCENT_KEY = "appAccent"
    }
}
