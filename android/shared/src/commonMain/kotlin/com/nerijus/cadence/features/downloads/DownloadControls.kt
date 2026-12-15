package com.nerijus.cadence.features.downloads

import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.DownloadForOffline
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Downloading
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import com.nerijus.cadence.app.LocalDownloads
import com.nerijus.cadence.designsystem.IconSize
import com.nerijus.cadence.designsystem.components.MenuItem
import com.nerijus.cadence.downloads.DownloadState
import com.nerijus.cadence.model.Track
import kotlin.math.roundToInt

private const val PERCENT = 100

/** A song menu's download item: Download, its progress, Retry or Remove Download. Shows nothing
 *  while downloads are off. `pick` closes the menu, then runs the action. */
@Composable
fun DownloadMenuItems(track: Track, pick: (() -> Unit) -> Unit) {
    val downloads = LocalDownloads.current
    if (!downloads.canDownload(track)) return
    when (val state = downloads.state(track)) {
        DownloadState.None -> MenuItem("Download", Icons.Outlined.Download) { pick { downloads.download(track) } }
        DownloadState.Queued -> MenuItem("Cancel Download", Icons.Outlined.Downloading) { pick { downloads.cancel(track) } }
        is DownloadState.Downloading -> DropdownMenuItem(
            text = { Text("Downloading… ${(state.progress * PERCENT).roundToInt()}%") },
            leadingIcon = { Icon(Icons.Outlined.Downloading, contentDescription = null) },
            onClick = { pick { downloads.cancel(track) } },
        )
        DownloadState.Downloaded -> MenuItem("Remove Download", Icons.Filled.Delete, isDestructive = true) {
            pick { downloads.remove(track) }
        }
        is DownloadState.Failed -> MenuItem("Retry Download", Icons.Outlined.Refresh) { pick { downloads.download(track) } }
    }
}

/** A list's Download All item, or Remove Downloads once every song is downloaded. */
@Composable
fun DownloadListMenuItems(tracks: List<Track>, pick: (() -> Unit) -> Unit) {
    val downloads = LocalDownloads.current
    val downloadable = tracks.filter(downloads::canDownload)
    if (downloadable.isEmpty()) return
    val isAllDownloaded = downloadable.all { downloads.state(it) == DownloadState.Downloaded }
    if (isAllDownloaded) {
        MenuItem("Remove Downloads", Icons.Filled.Delete, isDestructive = true) { pick { downloads.remove(downloadable) } }
    } else {
        MenuItem("Download All", Icons.Outlined.Download) { pick { downloads.download(downloadable) } }
    }
}

/** Beside a song: a filled symbol once it's downloaded, or a ring while it downloads. */
@Composable
fun DownloadBadge(track: Track) {
    val downloads = LocalDownloads.current
    if (!downloads.isEnabled) return
    when (val state = downloads.state(track)) {
        DownloadState.Downloaded -> Icon(
            Icons.Filled.DownloadForOffline,
            contentDescription = "Downloaded",
            modifier = Modifier.size(IconSize.downloadBadge),
            tint = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        DownloadState.Queued -> CircularProgressIndicator(
            modifier = Modifier.size(IconSize.downloadBadge),
            strokeWidth = IconSize.downloadRingWidth,
        )
        is DownloadState.Downloading -> CircularProgressIndicator(
            progress = { state.progress.toFloat() },
            modifier = Modifier.size(IconSize.downloadBadge),
            strokeWidth = IconSize.downloadRingWidth,
        )
        DownloadState.None, is DownloadState.Failed -> Unit
    }
}
