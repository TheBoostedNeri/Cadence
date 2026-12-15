package com.nerijus.cadence.app

import android.content.ComponentName
import android.content.Context
import android.content.pm.PackageManager
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.edit
import com.nerijus.cadence.designsystem.AppAccent

/** Preferences kept on this device, shared with the screens as Compose state. */
class AppSettings(context: Context) {
    private val appContext = context.applicationContext
    private val store = appContext.getSharedPreferences("settings", Context.MODE_PRIVATE)

    private var backgroundPlay by mutableStateOf(store.getBoolean(BACKGROUND_PLAY_KEY, false))
    private var downloads by mutableStateOf(store.getBoolean(DOWNLOADS_KEY, false))
    private var onboardingDone by mutableStateOf(store.getBoolean(ONBOARDING_KEY, false))
    private var chosenAccent by mutableStateOf(
        AppAccent.entries.firstOrNull { it.name.equals(store.getString(ACCENT_KEY, null), ignoreCase = true) }
            ?: AppAccent.Purple,
    )

    /** Experimental and unofficial: keep YouTube playing with the app in the background or the
     *  phone locked. Breaks YouTube's API Terms, so it's off unless turned on in Settings.
     *  (YouTube also plays with Now Playing closed while the app is on screen.) */
    var isBackgroundPlayEnabled: Boolean
        get() = backgroundPlay
        set(enabled) {
            backgroundPlay = enabled
            store.edit { putBoolean(BACKGROUND_PLAY_KEY, enabled) }
        }

    /** Experimental and unofficial: save YouTube songs on this device to play offline. Breaks
     *  YouTube's Terms, so it's off unless turned on in Settings. Turning it off hides downloads
     *  and plays songs online again, but keeps the files. */
    var isDownloadsEnabled: Boolean
        get() = downloads
        set(enabled) {
            downloads = enabled
            store.edit { putBoolean(DOWNLOADS_KEY, enabled) }
        }

    var hasCompletedOnboarding: Boolean
        get() = onboardingDone
        set(done) {
            onboardingDone = done
            store.edit { putBoolean(ONBOARDING_KEY, done) }
        }

    var isAutoplayEnabled: Boolean
        get() = store.getBoolean(AUTOPLAY_KEY, false)
        set(enabled) = store.edit { putBoolean(AUTOPLAY_KEY, enabled) }

    /** The app's main color, chosen in Settings. Purple, the brand color, by default. */
    val accent: AppAccent get() = chosenAccent

    /** Picks a new app color and the launcher icon to match, like the iPhone app's alternate
     *  icons. Each icon is an activity alias in the manifest, `LauncherPurple` and so on, and
     *  only the chosen one is enabled. */
    fun chooseAccent(accent: AppAccent) {
        chosenAccent = accent
        store.edit { putString(ACCENT_KEY, accent.name.lowercase()) }
        val packageManager = appContext.packageManager
        AppAccent.entries.forEach { each ->
            packageManager.setComponentEnabledSetting(
                ComponentName(appContext, "${appContext.packageName}.Launcher${each.name}"),
                if (each == accent) PackageManager.COMPONENT_ENABLED_STATE_ENABLED else PackageManager.COMPONENT_ENABLED_STATE_DISABLED,
                PackageManager.DONT_KILL_APP,
            )
        }
    }

    private companion object {
        const val BACKGROUND_PLAY_KEY = "experimental.youtubeBackgroundPlay"
        const val DOWNLOADS_KEY = "experimental.downloads"
        const val ONBOARDING_KEY = "hasCompletedOnboarding"
        const val AUTOPLAY_KEY = "autoplay"
        const val ACCENT_KEY = "appAccent"
    }
}
