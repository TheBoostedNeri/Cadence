package com.nerijus.cadence.platform

import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import java.awt.Toolkit
import java.awt.datatransfer.StringSelection
import java.util.Locale
import kotlin.math.abs
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.SideEffect
import org.schabi.newpipe.extractor.MediaFormat

/** Escape and the mouse's back button, through [DesktopBack]. */
@Composable
actual fun BackHandler(enabled: Boolean, onBack: () -> Unit) {
    val handler = remember { DesktopBack.Handler(enabled, onBack) }
    // Kept current without re-registering, so the handler keeps its place.
    SideEffect {
        handler.enabled = enabled
        handler.onBack = onBack
    }
    DisposableEffect(handler) {
        DesktopBack.add(handler)
        onDispose { DesktopBack.remove(handler) }
    }
}

@Composable
actual fun rememberShareLink(): (url: String) -> Unit = remember {
    { url -> Toolkit.getDefaultToolkit().systemClipboard.setContents(StringSelection(url), null) }
}

@Composable
actual fun rememberFileSizeText(): (bytes: Long) -> String = remember { ::shortFileSize }

/** Like Android's short sizes: decimal units, one decimal place under 10. */
internal fun shortFileSize(bytes: Long): String {
    val units = listOf("B", "kB", "MB", "GB", "TB")
    var value = bytes.toDouble()
    var unit = 0
    while (value >= 900 && unit < units.lastIndex) {
        value /= 1000
        unit += 1
    }
    val number = when {
        unit == 0 || value >= 10 -> String.format(Locale.getDefault(), "%.0f", value)
        else -> String.format(Locale.getDefault(), "%.1f", value)
    }
    return "$number ${units[unit]}"
}

actual fun relativeTimeText(epochMillis: Long, nowMillis: Long): String {
    val minutes = (nowMillis - epochMillis) / 60_000
    val isFuture = minutes < 0
    val (count, unit) = when (val span = abs(minutes)) {
        0L -> return "now"
        in 1..59 -> span to "minute"
        in 60..(24 * 60 - 1) -> span / 60 to "hour"
        in (24 * 60)..(7 * 24 * 60 - 1) -> span / (24 * 60) to "day"
        in (7 * 24 * 60)..(30 * 24 * 60 - 1) -> span / (7 * 24 * 60) to "week"
        in (30 * 24 * 60)..(365 * 24 * 60 - 1) -> span / (30 * 24 * 60) to "month"
        else -> span / (365 * 24 * 60) to "year"
    }
    val text = "$count $unit${if (count == 1L) "" else "s"}"
    return if (isFuture) "in $text" else "$text ago"
}

/** Windows' screen readers don't explore by touch. */
@Composable
actual fun rememberIsScreenReaderOn(): Boolean = false

@Composable
actual fun rememberNotificationPermissionRequest(): () -> Unit = remember { {} }

/** The desktop window draws its own title bar, so there are no system bar icons to change. */
@Composable
actual fun LightSystemBarIcons(statusBar: Boolean, navigationBar: Boolean) = Unit

actual val canBlurLayers: Boolean get() = true

internal actual val downloadFormats = listOf(
    MediaFormat.WEBMA_OPUS,
    MediaFormat.WEBMA,
)

internal actual val downloadExtension = "webm"
