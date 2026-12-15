package com.nerijus.cadence.platform

import android.Manifest
import android.content.Intent
import android.os.Build
import android.text.format.DateUtils
import android.text.format.Formatter
import android.view.accessibility.AccessibilityManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.core.view.WindowCompat
import com.nerijus.cadence.app.findActivity
import androidx.activity.compose.BackHandler as ActivityBackHandler
import org.schabi.newpipe.extractor.MediaFormat

@Composable
actual fun BackHandler(enabled: Boolean, onBack: () -> Unit) = ActivityBackHandler(enabled, onBack)

@Composable
actual fun rememberShareLink(): (url: String) -> Unit {
    val context = LocalContext.current
    return remember(context) {
        { url ->
            val send = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, url)
            context.startActivity(Intent.createChooser(send, null))
        }
    }
}

@Composable
actual fun rememberFileSizeText(): (bytes: Long) -> String {
    val context = LocalContext.current
    return remember(context) { { bytes -> Formatter.formatShortFileSize(context, bytes) } }
}

actual fun relativeTimeText(epochMillis: Long, nowMillis: Long): String =
    DateUtils.getRelativeTimeSpanString(epochMillis, nowMillis, DateUtils.MINUTE_IN_MILLIS).toString()

@Composable
actual fun rememberIsScreenReaderOn(): Boolean {
    val context = LocalContext.current
    return remember(context) {
        context.getSystemService(AccessibilityManager::class.java)?.isTouchExplorationEnabled == true
    }
}

@Composable
actual fun rememberNotificationPermissionRequest(): () -> Unit {
    // Background play works without it; the notification just doesn't show.
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {}
    return {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            launcher.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
    }
}

@Composable
actual fun LightSystemBarIcons(statusBar: Boolean, navigationBar: Boolean) {
    val view = LocalView.current
    DisposableEffect(view, statusBar, navigationBar) {
        val window = view.context.findActivity()?.window ?: return@DisposableEffect onDispose {}
        val controller = WindowCompat.getInsetsController(window, view)
        val wereStatusBarIconsDark = controller.isAppearanceLightStatusBars
        val wereNavigationBarIconsDark = controller.isAppearanceLightNavigationBars
        if (statusBar) controller.isAppearanceLightStatusBars = false
        if (navigationBar) controller.isAppearanceLightNavigationBars = false
        onDispose {
            if (statusBar) controller.isAppearanceLightStatusBars = wereStatusBarIconsDark
            if (navigationBar) controller.isAppearanceLightNavigationBars = wereNavigationBarIconsDark
        }
    }
}

actual val canBlurLayers: Boolean get() = Build.VERSION.SDK_INT >= Build.VERSION_CODES.S

internal actual val downloadFormats = listOf(MediaFormat.M4A)

/** Unchanged from before desktop, so songs already on phones are found. */
internal actual val downloadExtension = "m4a"
