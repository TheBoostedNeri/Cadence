package com.nerijus.cadence.features.downloads

import android.text.format.Formatter
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.DownloadForOffline
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import com.nerijus.cadence.app.LocalBottomBarSpace
import com.nerijus.cadence.app.LocalDownloads
import com.nerijus.cadence.app.LocalPlayer
import com.nerijus.cadence.designsystem.Spacing
import com.nerijus.cadence.designsystem.components.EmptyState
import com.nerijus.cadence.designsystem.components.PlayShuffleButtons
import com.nerijus.cadence.designsystem.components.SubPage
import com.nerijus.cadence.designsystem.components.TrackRemoval
import com.nerijus.cadence.designsystem.components.TrackRow

/** Songs saved on this device, newest first. It reads only the device's own list, so it works
 *  offline. */
@Composable
fun DownloadsScreen() {
    val downloads = LocalDownloads.current
    val player = LocalPlayer.current
    val context = LocalContext.current
    var isConfirmingRemoveAll by remember { mutableStateOf(false) }
    val tracks = downloads.songs.map { it.track }

    SubPage(
        "Downloads",
        actions = {
            if (tracks.isNotEmpty()) {
                TextButton(onClick = { isConfirmingRemoveAll = true }) {
                    Text("Remove All", color = MaterialTheme.colorScheme.error)
                }
            }
        },
    ) {
        if (tracks.isEmpty()) {
            EmptyState(
                title = "No Downloads",
                icon = Icons.Outlined.DownloadForOffline,
                message = "Choose Download from a song's menu, or Download All on a playlist, to listen without a connection.",
            )
        } else {
            LazyColumn(contentPadding = PaddingValues(bottom = Spacing.large + LocalBottomBarSpace.current)) {
                item {
                    Column(
                        modifier = Modifier.fillMaxWidth().padding(vertical = Spacing.large),
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(Spacing.medium),
                    ) {
                        PlayShuffleButtons { shuffled -> player.play(if (shuffled) tracks.shuffled() else tracks) }
                        Text(
                            "${tracks.size} songs · ${Formatter.formatShortFileSize(context, downloads.totalBytes)}",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
                itemsIndexed(tracks, key = { _, track -> track.id }) { index, track ->
                    TrackRow(
                        track,
                        isCurrent = track.isSameSong(player.currentTrack),
                        onClick = { player.play(tracks, index) },
                        removal = TrackRemoval("Remove Download") { downloads.remove(track) },
                    )
                }
            }
        }
    }

    if (isConfirmingRemoveAll) {
        RemoveAllDownloadsDialog(onDismiss = { isConfirmingRemoveAll = false }) { downloads.removeAll() }
    }
}

/** Confirms removing every downloaded song from this device. */
@Composable
fun RemoveAllDownloadsDialog(onDismiss: () -> Unit, onConfirm: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Remove all downloads?") },
        text = { Text("Downloaded songs are deleted from this device. Your playlists aren't affected.") },
        confirmButton = {
            TextButton(onClick = {
                onDismiss()
                onConfirm()
            }) { Text("Remove All", color = MaterialTheme.colorScheme.error) }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel") } },
    )
}
