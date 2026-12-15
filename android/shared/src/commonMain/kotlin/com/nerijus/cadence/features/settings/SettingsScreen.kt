package com.nerijus.cadence.features.settings

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Article
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.Cancel
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Key
import androidx.compose.material.icons.filled.LibraryMusic
import androidx.compose.material.icons.filled.Lyrics
import androidx.compose.material.icons.filled.PhonelinkLock
import androidx.compose.material.icons.filled.PrivacyTip
import androidx.compose.material.icons.filled.TextFields
import androidx.compose.material.icons.outlined.DownloadForOffline
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.ListItem
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import com.nerijus.cadence.app.AppTab
import com.nerijus.cadence.app.LocalAppContainer
import com.nerijus.cadence.app.LocalRouter
import com.nerijus.cadence.app.Route
import com.nerijus.cadence.config.LegalLink
import com.nerijus.cadence.designsystem.AppAccent
import com.nerijus.cadence.designsystem.ArtworkSize
import com.nerijus.cadence.designsystem.Layout
import com.nerijus.cadence.designsystem.Palette
import com.nerijus.cadence.designsystem.Spacing
import com.nerijus.cadence.designsystem.TouchTarget
import com.nerijus.cadence.designsystem.components.ArtworkImage
import com.nerijus.cadence.designsystem.components.SubPage
import com.nerijus.cadence.features.account.ConnectAccountButton
import com.nerijus.cadence.features.downloads.RemoveAllDownloadsDialog
import com.nerijus.cadence.model.AppError
import com.nerijus.cadence.model.ChannelProfile
import com.nerijus.cadence.model.LoadState
import kotlinx.coroutines.launch
import com.nerijus.cadence.platform.BackHandler
import com.nerijus.cadence.platform.rememberFileSizeText
import com.nerijus.cadence.platform.rememberNotificationPermissionRequest
import androidx.compose.material.icons.filled.SystemUpdate
import com.nerijus.cadence.updates.AppUpdates
import com.nerijus.cadence.updates.UpdateState

/** The YouTube account, experimental options, what's configured, and the legal links YouTube's
 *  policies require. */
@Composable
fun SettingsScreen() {
    val container = LocalAppContainer.current
    val router = LocalRouter.current
    val auth = container.auth
    val settings = container.settings
    val uriHandler = LocalUriHandler.current
    val scope = rememberCoroutineScope()
    var profile by remember { mutableStateOf<LoadState<ChannelProfile?>>(LoadState.Idle) }
    var isConfirmingDisconnect by remember { mutableStateOf(false) }
    var isConfirmingRemoveDownloads by remember { mutableStateOf(false) }
    val downloads = container.downloads
    val fileSizeText = rememberFileSizeText()
    val close = { router.isSettingsPresented = false }
    // Background play works without it; the notification just doesn't show.
    val requestNotificationPermission = rememberNotificationPermissionRequest()

    BackHandler(onBack = close)
    LaunchedEffect(auth.isSignedIn) {
        if (!auth.isSignedIn) {
            profile = LoadState.Idle
            return@LaunchedEffect
        }
        profile = LoadState.Loading
        profile = try {
            LoadState.Loaded(container.api.myChannel())
        } catch (error: Exception) {
            LoadState.Failed(AppError.from(error))
        }
    }

    SubPage("Settings", showsBack = false, actions = { TextButton(onClick = close) { Text("Done") } }) {
        Column(
            Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .windowInsetsPadding(WindowInsets.navigationBars)
                .padding(bottom = Spacing.xLarge),
        ) {
            Section("YouTube Account") {
                if (auth.isSignedIn) {
                    when (val state = profile) {
                        LoadState.Idle, LoadState.Loading -> ListItem(
                            headlineContent = { Text("Loading account…") },
                            leadingContent = { CircularProgressIndicator(Modifier.size(ArtworkSize.mini)) },
                            colors = clear(),
                        )
                        is LoadState.Loaded -> ListItem(
                            headlineContent = { Text(state.value?.title ?: "YouTube Account") },
                            supportingContent = { Text("Connected", color = Palette.success) },
                            leadingContent = {
                                ArtworkImage(state.value?.avatarUrl, Modifier.size(ArtworkSize.row).clip(CircleShape))
                            },
                            colors = clear(),
                        )
                        is LoadState.Failed -> ListItem(
                            headlineContent = { Text(state.error.title) },
                            supportingContent = { Text(state.error.message) },
                            leadingContent = { Icon(state.error.icon, contentDescription = null, tint = Palette.warning) },
                            colors = clear(),
                        )
                    }
                    ListItem(
                        headlineContent = { Text("Disconnect Account", color = MaterialTheme.colorScheme.error) },
                        modifier = Modifier.clickable { isConfirmingDisconnect = true },
                        colors = clear(),
                    )
                } else {
                    Column(Modifier.padding(Spacing.large), verticalArrangement = Arrangement.spacedBy(Spacing.medium)) {
                        Text(
                            "Connect to play your YouTube playlists, create new ones and add songs.",
                            style = MaterialTheme.typography.bodyMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        ConnectAccountButton()
                    }
                }
            }

            Section(
                "Experimental",
                footer = "Lights up synced lyrics word by word. LRCLIB only times whole lines, so the pace within a line is estimated.",
            ) {
                ToggleRow("Word-by-Word Lyrics", Icons.Filled.TextFields, container.lyrics.isWordSweepEnabled) {
                    container.lyrics.isWordSweepEnabled = it
                }
            }
            Section(
                footer = "Unofficial and for personal use only: keeps YouTube playing in the background or with the phone locked, with controls in a notification.",
            ) {
                ToggleRow("YouTube Background Play", Icons.Filled.PhonelinkLock, settings.isBackgroundPlayEnabled) { isOn ->
                    settings.isBackgroundPlayEnabled = isOn
                    container.player.backgroundPlaySettingChanged()
                    // The controls show in a notification, which Android 13 and later ask about.
                    if (isOn) requestNotificationPermission()
                }
            }

            Section(
                footer = "Unofficial and for personal use only: saves YouTube songs on this device to play without a connection. " +
                    "It may stop working when YouTube changes; songs already downloaded keep playing.",
            ) {
                ToggleRow("YouTube Downloads", Icons.Outlined.DownloadForOffline, settings.isDownloadsEnabled) { isOn ->
                    settings.isDownloadsEnabled = isOn
                }
                if (settings.isDownloadsEnabled && downloads.songs.isNotEmpty()) {
                    ListItem(
                        headlineContent = { Text("Downloaded Songs") },
                        leadingContent = { Icon(Icons.Filled.LibraryMusic, contentDescription = null) },
                        trailingContent = { Text(downloads.songs.size.toString()) },
                        modifier = Modifier.clickable {
                            close()
                            router.select(AppTab.Playlists)
                            router.push(Route.Downloads)
                        },
                        colors = clear(),
                    )
                    ListItem(
                        headlineContent = { Text("Storage Used") },
                        trailingContent = { Text(fileSizeText(downloads.totalBytes)) },
                        colors = clear(),
                    )
                    ListItem(
                        headlineContent = { Text("Remove All Downloads", color = MaterialTheme.colorScheme.error) },
                        leadingContent = { Icon(Icons.Filled.Delete, contentDescription = null, tint = MaterialTheme.colorScheme.error) },
                        modifier = Modifier.clickable { isConfirmingRemoveDownloads = true },
                        colors = clear(),
                    )
                }
            }

            Section("Configuration", footer = "Set these in Config/Secrets.xcconfig, then build the app again. Browsing works with an API key or a connected account.") {
                StatusRow("YouTube API key", container.api.hasApiKey)
                StatusRow("Google client ID", auth.isConfigured)
                ListItem(
                    headlineContent = { Text("Charts region") },
                    trailingContent = { Text(container.api.regionName) },
                    colors = clear(),
                )
            }

            container.updates?.let { updates ->
                Section("Updates") { UpdatesRow(updates) }
            }

            Section("About") {
                LinkRow("YouTube Terms of Service", Icons.AutoMirrored.Filled.Article) { uriHandler.openUri(LegalLink.YOUTUBE_TERMS) }
                LinkRow("Google Privacy Policy", Icons.Filled.PrivacyTip) { uriHandler.openUri(LegalLink.GOOGLE_PRIVACY) }
                LinkRow("Manage Google Account Access", Icons.Filled.Key) { uriHandler.openUri(LegalLink.MANAGE_ACCESS) }
                LinkRow("Lyrics by LRCLIB", Icons.Filled.Lyrics) { uriHandler.openUri(LegalLink.LRCLIB) }
                LinkRow("Show Onboarding Again", Icons.Filled.AutoAwesome) {
                    close()
                    settings.hasCompletedOnboarding = false
                }
            }

            Section("App Color", footer = "Used for buttons, highlights, the song that's playing and the app icon.") {
                AccentPicker(settings.accent, onChoose = settings::chooseAccent)
            }
        }
    }

    if (isConfirmingRemoveDownloads) {
        RemoveAllDownloadsDialog(onDismiss = { isConfirmingRemoveDownloads = false }) { downloads.removeAll() }
    }

    if (isConfirmingDisconnect) {
        AlertDialog(
            onDismissRequest = { isConfirmingDisconnect = false },
            title = { Text("Disconnect your YouTube account?") },
            text = { Text("Your playlists stay on YouTube. Recently played history on this device is kept.") },
            confirmButton = {
                TextButton(onClick = {
                    isConfirmingDisconnect = false
                    scope.launch { container.signOut() }
                }) { Text("Disconnect", color = MaterialTheme.colorScheme.error) }
            },
            dismissButton = { TextButton(onClick = { isConfirmingDisconnect = false }) { Text("Cancel") } },
        )
    }
}

/** The version, what the last check found, and the one thing to do next. */
@Composable
private fun UpdatesRow(updates: AppUpdates) {
    val state = updates.state
    val status = when (state) {
        UpdateState.Idle -> null
        UpdateState.Checking -> "Checking for updates…"
        UpdateState.UpToDate -> "Up to date"
        is UpdateState.Available -> "Version ${state.version} is available"
        is UpdateState.Downloading -> "Downloading ${state.version}…" +
            (state.fraction?.let { " ${(it * 100).toInt()}%" } ?: "")
        is UpdateState.Installing -> "Closing to install ${state.version}…"
        is UpdateState.Failed -> state.message
    }
    val action = when (state) {
        UpdateState.Idle, UpdateState.UpToDate, is UpdateState.Failed -> "Check Now" to updates::check
        is UpdateState.Available -> (if (state.canInstall) "Install and Restart" else "Download") to updates::install
        else -> null
    }
    ListItem(
        headlineContent = { Text("Cadence ${updates.currentVersion}") },
        supportingContent = status?.let { text ->
            {
                Text(
                    text,
                    color = when (state) {
                        is UpdateState.Failed -> Palette.warning
                        is UpdateState.Available -> MaterialTheme.colorScheme.primary
                        else -> MaterialTheme.colorScheme.onSurfaceVariant
                    },
                )
            }
        },
        leadingContent = { Icon(Icons.Filled.SystemUpdate, contentDescription = null) },
        trailingContent = {
            when {
                action != null -> TextButton(onClick = action.second) { Text(action.first) }
                else -> CircularProgressIndicator(Modifier.size(ArtworkSize.mini))
            }
        },
        colors = clear(),
    )
}

@Composable
private fun clear() = ListItemDefaults.colors(containerColor = Color.Transparent)

/** A swatch for each app color; the chosen one wears a ring and a checkmark. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AccentPicker(chosen: AppAccent, onChoose: (AppAccent) -> Unit) {
    val isDark = isSystemInDarkTheme()
    FlowRow(
        modifier = Modifier.fillMaxWidth().padding(horizontal = Spacing.medium, vertical = Spacing.small),
        horizontalArrangement = Arrangement.spacedBy(Spacing.xSmall),
    ) {
        AppAccent.entries.forEach { accent ->
            val color = accent.color(isDark)
            val isSelected = accent == chosen
            Box(
                modifier = Modifier
                    .size(TouchTarget.minimum)
                    .clip(CircleShape)
                    .selectable(selected = isSelected, role = Role.RadioButton, onClick = { onChoose(accent) })
                    .semantics { contentDescription = accent.title },
                contentAlignment = Alignment.Center,
            ) {
                if (isSelected) {
                    Box(Modifier.size(Layout.colorSwatchSide + Layout.colorSwatchRingGap * 2).border(Layout.colorSwatchRingWidth, color, CircleShape))
                }
                Box(
                    Modifier.size(Layout.colorSwatchSide).background(color, CircleShape),
                    contentAlignment = Alignment.Center,
                ) {
                    if (isSelected) {
                        Icon(Icons.Filled.Check, contentDescription = null, tint = Palette.onBrand, modifier = Modifier.size(Layout.inlineIconSide + Spacing.xSmall))
                    }
                }
            }
        }
    }
}

@Composable
private fun Section(title: String? = null, footer: String? = null, content: @Composable () -> Unit) {
    Column(Modifier.fillMaxWidth().padding(top = Spacing.large)) {
        title?.let {
            Text(
                it,
                modifier = Modifier.padding(horizontal = Spacing.large, vertical = Spacing.small),
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.primary,
            )
        }
        content()
        footer?.let {
            Text(
                it,
                modifier = Modifier.padding(horizontal = Spacing.large),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        HorizontalDivider(Modifier.padding(top = Spacing.large))
    }
}

@Composable
private fun ToggleRow(title: String, icon: ImageVector, isOn: Boolean, onChange: (Boolean) -> Unit) {
    ListItem(
        headlineContent = { Text(title) },
        leadingContent = { Icon(icon, contentDescription = null) },
        trailingContent = { Switch(checked = isOn, onCheckedChange = onChange) },
        modifier = Modifier.clickable { onChange(!isOn) },
        colors = clear(),
    )
}

@Composable
private fun StatusRow(title: String, isConfigured: Boolean) {
    val color = if (isConfigured) Palette.success else Palette.warning
    ListItem(
        headlineContent = { Text(title) },
        trailingContent = {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(Spacing.xSmall)) {
                Icon(if (isConfigured) Icons.Filled.CheckCircle else Icons.Filled.Cancel, contentDescription = null, tint = color)
                Text(if (isConfigured) "Configured" else "Missing", color = color)
            }
        },
        colors = clear(),
    )
}

@Composable
private fun LinkRow(title: String, icon: ImageVector, onClick: () -> Unit) {
    ListItem(
        headlineContent = { Text(title, color = MaterialTheme.colorScheme.primary) },
        leadingContent = { Icon(icon, contentDescription = null, tint = MaterialTheme.colorScheme.primary) },
        modifier = Modifier.clickable(onClick = onClick),
        colors = clear(),
    )
}
