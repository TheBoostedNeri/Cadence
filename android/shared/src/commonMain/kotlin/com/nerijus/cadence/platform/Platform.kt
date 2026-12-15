package com.nerijus.cadence.platform

import androidx.compose.runtime.Composable
import org.schabi.newpipe.extractor.MediaFormat

/**
 * What the shared screens need from the platform they run on. Android's versions are what the
 * Android app always did; the desktop's are the Windows (and macOS) equivalents.
 */

/** Handles the system Back gesture or button while [enabled]; desktop has none, so it never fires there. */
@Composable
expect fun BackHandler(enabled: Boolean = true, onBack: () -> Unit)

/** Shares a link: Android's share sheet; on desktop, copied to the clipboard. */
@Composable
expect fun rememberShareLink(): (url: String) -> Unit

/** A short size, such as "12 MB", as the platform writes it. */
@Composable
expect fun rememberFileSizeText(): (bytes: Long) -> String

/** "2 days ago": how long before [nowMillis] [epochMillis] was, to the minute. */
expect fun relativeTimeText(epochMillis: Long, nowMillis: Long): String

/** Whether a screen reader that explores by touch is on, so controls shouldn't hide themselves. */
@Composable
expect fun rememberIsScreenReaderOn(): Boolean

/** Asks to show notifications, where the platform asks (Android 13 and later); elsewhere does nothing. */
@Composable
expect fun rememberNotificationPermissionRequest(): () -> Unit

/** Light system bar icons while this is in the composition, for dark screens under the bars. */
@Composable
expect fun LightSystemBarIcons(statusBar: Boolean = true, navigationBar: Boolean = true)

/** Whether graphics layers can blur: Android 12 and later, and always on desktop. */
expect val canBlurLayers: Boolean

/** The audio formats downloads are saved in, best first, which the platform's player plays: AAC in
 *  M4A on Android; Opus in WebM on desktop, whose Chromium has no AAC. */
internal expect val downloadFormats: List<MediaFormat>

/** The extension downloaded songs' files are saved with. */
internal expect val downloadExtension: String
