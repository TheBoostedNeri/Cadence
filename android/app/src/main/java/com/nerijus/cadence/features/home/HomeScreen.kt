package com.nerijus.cadence.features.home

import android.text.format.DateUtils
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextOverflow
import com.nerijus.cadence.app.LocalBottomBarSpace
import com.nerijus.cadence.app.AppTab
import com.nerijus.cadence.app.LocalAppContainer
import com.nerijus.cadence.app.LocalPlayer
import com.nerijus.cadence.app.LocalRouter
import com.nerijus.cadence.app.Route
import com.nerijus.cadence.designsystem.ArtworkSize
import com.nerijus.cadence.designsystem.BlurRadius
import com.nerijus.cadence.designsystem.Layout
import com.nerijus.cadence.designsystem.Opacity
import com.nerijus.cadence.designsystem.Palette
import com.nerijus.cadence.designsystem.Radius
import com.nerijus.cadence.designsystem.Spacing
import com.nerijus.cadence.designsystem.TouchTarget
import com.nerijus.cadence.designsystem.backgroundGradient
import com.nerijus.cadence.designsystem.components.ArtworkImage
import com.nerijus.cadence.designsystem.components.BlurredArtwork
import com.nerijus.cadence.designsystem.components.ErrorDialog
import com.nerijus.cadence.designsystem.components.Hero
import com.nerijus.cadence.designsystem.components.HeroSheet
import com.nerijus.cadence.designsystem.components.InlineError
import com.nerijus.cadence.designsystem.components.LightStatusBarIconsOverHero
import com.nerijus.cadence.designsystem.components.Refreshable
import com.nerijus.cadence.designsystem.components.SectionHeader
import com.nerijus.cadence.designsystem.components.ShelfLoading
import com.nerijus.cadence.designsystem.components.SongColumns
import com.nerijus.cadence.designsystem.components.SubPage
import com.nerijus.cadence.designsystem.components.TabPage
import com.nerijus.cadence.designsystem.components.TrackCarousel
import com.nerijus.cadence.designsystem.components.TrackRow
import com.nerijus.cadence.designsystem.components.isWideWindow
import com.nerijus.cadence.features.account.ConnectAccountButton
import com.nerijus.cadence.model.AddedTrack
import com.nerijus.cadence.model.LoadState
import com.nerijus.cadence.model.Playlist
import com.nerijus.cadence.model.Track
import java.time.Instant
import java.util.Calendar

private object HomeContent {
    /** How many recent plays the hero's Play queues up, newest first. */
    const val RECENTS_LIMIT = 12
    const val TRENDING_PREVIEW_COUNT = 10
    /** Playlist shortcuts: two columns of three on a phone, more across on a tablet. */
    const val QUICK_PICKS = 6
    const val WIDE_QUICK_PICKS = 8
    /** How many plays put a song On Repeat. */
    const val ON_REPEAT_MIN_PLAYS = 2
    const val MORNING_START_HOUR = 5
    const val AFTERNOON_START_HOUR = 12
    const val EVENING_START_HOUR = 17
}

/** The songs the hero offers, and why: the most recently played song (recorded the moment it
 *  starts) followed by the ones before it, else a liked song, else the top of the charts. */
private class HeroFeature(val eyebrow: String, val tracks: List<Track>)

/**
 * Home, laid out like an artist's page, as on iPhone: a full-bleed hero with the song to play
 * next, its artwork blurring progressively behind the greeting, then the page on a sheet rising
 * over it, with shelves of songs in swipeable columns, frosted playlist tiles and carousels.
 * Personal shelves with an account connected; a connect prompt and Trending otherwise. Each shelf
 * loads and fails on its own, so one problem never blanks the whole screen.
 */
@Composable
fun HomeScreen() {
    val container = LocalAppContainer.current
    val router = LocalRouter.current
    val home = container.home
    val discover = container.discover
    val isSignedIn = container.auth.isSignedIn

    LaunchedEffect(isSignedIn) {
        if (isSignedIn) home.loadIfNeeded()
        discover.loadIfNeeded()
    }

    val recentTracks = container.recents.plays.take(HomeContent.RECENTS_LIMIT).map { it.track }
    val liked = (home.liked as? LoadState.Loaded)?.value.orEmpty()
    val trending = (discover.trending as? LoadState.Loaded)?.value.orEmpty()
    val hero = when {
        recentTracks.isNotEmpty() -> HeroFeature("Pick up where you left off", recentTracks)
        isSignedIn && liked.isNotEmpty() -> HeroFeature("From your Liked Music", liked)
        trending.isNotEmpty() -> HeroFeature("Trending now", trending)
        else -> null
    }
    // A song for the hero may still arrive, so it holds its place instead of popping in.
    val isHeroPending = (isSignedIn && home.liked.isPending) || discover.trending.isPending
    val onRefresh = {
        if (isSignedIn) home.load(force = true)
        discover.reload()
    }
    val isRefreshing = home.isRefreshing || discover.isRefreshing

    if (hero == null && !isHeroPending) {
        // Nothing to feature, like signed out without an API key: a plain page.
        TabPage("Home", actions = { SettingsButton(overArtwork = false) }) {
            Refreshable(isRefreshing, onRefresh) {
                LazyColumn(contentPadding = PaddingValues(top = Spacing.large, bottom = Spacing.large + LocalBottomBarSpace.current)) {
                    item {
                        Column(verticalArrangement = Arrangement.spacedBy(Spacing.xxLarge)) {
                            Greeting(home.firstName, isSignedIn)
                            Shelves(isSignedIn)
                        }
                    }
                }
            }
        }
    } else {
        HeroPage(hero, home.firstName, isSignedIn, isRefreshing, onRefresh)
    }
    ErrorDialog(home.refreshError) { home.refreshError = null }
}

@Composable
private fun HeroPage(
    hero: HeroFeature?,
    firstName: String?,
    isSignedIn: Boolean,
    isRefreshing: Boolean,
    onRefresh: () -> Unit,
) {
    val player = LocalPlayer.current
    val listState = rememberLazyListState()
    BoxWithConstraints(Modifier.fillMaxSize().background(backgroundGradient())) {
        // As tall as the page is wide, but never more than about two thirds of it.
        val heroHeight = minOf(maxWidth, maxHeight * Layout.homeHeroMaxHeightFraction)
        val pageHeight = maxHeight
        val heroHeightPx = with(LocalDensity.current) { heroHeight.toPx() }
        val topBarPx = with(LocalDensity.current) { (TouchTarget.minimum + Spacing.xLarge).toPx() } +
            WindowInsets.statusBars.getTop(LocalDensity.current)
        // "Home" moves into a bar once the hero scrolls away, like an artist's name.
        val isPastHero by remember {
            derivedStateOf {
                listState.firstVisibleItemIndex > 0 || listState.firstVisibleItemScrollOffset > heroHeightPx - topBarPx
            }
        }
        // The greeting and the song fade out over the first half of the hero scrolled away.
        val heroTextAlpha by remember {
            derivedStateOf {
                if (listState.firstVisibleItemIndex > 0) 0f
                else 1f - (listState.firstVisibleItemScrollOffset / (heroHeightPx / 2)).coerceIn(0f, 1f)
            }
        }
        LightStatusBarIconsOverHero(isOver = !isPastHero)

        Refreshable(isRefreshing, onRefresh) {
            // Ends clear of the floating mini player and tab bar.
            LazyColumn(state = listState, modifier = Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = LocalBottomBarSpace.current)) {
                item {
                    Hero(
                        hero?.tracks?.firstOrNull()?.let { it.largeArtworkUrl ?: it.artworkUrl },
                        heroHeight,
                        // The hero is the first item, so its offset is how far it has scrolled.
                        scrolledPx = { if (listState.firstVisibleItemIndex == 0) listState.firstVisibleItemScrollOffset.toFloat() else 0f },
                        parallaxRate = Layout.heroParallaxRate,
                    ) {
                        HeroInfo(
                            greeting = greeting(firstName),
                            eyebrow = hero?.eyebrow,
                            track = hero?.tracks?.firstOrNull(),
                            onPlay = { hero?.let { player.play(it.tracks) } },
                            modifier = Modifier.graphicsLayer { alpha = heroTextAlpha },
                        )
                    }
                }
                item {
                    HeroSheet(
                        Modifier.defaultMinSize(minHeight = pageHeight),
                        color = MaterialTheme.colorScheme.background,
                    ) {
                        Column(
                            Modifier.padding(top = Spacing.xLarge, bottom = Spacing.xxxLarge),
                            verticalArrangement = Arrangement.spacedBy(Spacing.xxLarge),
                        ) {
                            Shelves(isSignedIn)
                        }
                    }
                }
            }
        }

        // Settings floats over the hero; once it scrolls away, a bar with "Home" fades in under it.
        AnimatedVisibility(isPastHero, enter = fadeIn(), exit = fadeOut()) {
            Row(
                Modifier
                    .fillMaxWidth()
                    .background(MaterialTheme.colorScheme.background)
                    .windowInsetsPadding(WindowInsets.statusBars)
                    .height(TouchTarget.minimum + Spacing.small),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    "Home",
                    modifier = Modifier.padding(horizontal = Spacing.large).semantics { heading() },
                    style = MaterialTheme.typography.titleLarge,
                )
            }
        }
        Box(
            Modifier
                .align(Alignment.TopEnd)
                .windowInsetsPadding(WindowInsets.statusBars)
                .padding(top = Spacing.xSmall, end = Spacing.xSmall),
        ) {
            SettingsButton(overArtwork = !isPastHero)
        }
    }
}

/** Black (white in dark mode), on a soft circle while over the artwork, rather than the app
 *  color. */
@Composable
private fun SettingsButton(overArtwork: Boolean) {
    val router = LocalRouter.current
    IconButton(
        onClick = { router.isSettingsPresented = true },
        colors = IconButtonDefaults.iconButtonColors(
            containerColor = if (overArtwork) MaterialTheme.colorScheme.background.copy(alpha = Opacity.glassFill) else Color.Transparent,
            contentColor = MaterialTheme.colorScheme.onBackground,
        ),
    ) {
        Icon(Icons.Filled.Settings, contentDescription = "Settings")
    }
}

/** The greeting over the hero, and the featured song on a dark pane. */
@Composable
private fun HeroInfo(
    greeting: String,
    eyebrow: String?,
    track: Track?,
    onPlay: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier
            .fillMaxWidth()
            .padding(Spacing.large)
            // Clear of the page's sheet, which rises over the hero's bottom edge.
            .padding(bottom = Layout.heroSheetOverlap),
        verticalArrangement = Arrangement.spacedBy(Spacing.medium),
    ) {
        Text(
            greeting,
            modifier = Modifier.semantics { heading() },
            style = MaterialTheme.typography.headlineMedium.merge(
                TextStyle(shadow = Shadow(Palette.playerBackground.copy(alpha = Opacity.scrim), blurRadius = 24f)),
            ),
            color = Palette.onPlayer,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
        )
        if (track != null) {
            val secondary = Palette.onPlayer.copy(alpha = Opacity.secondaryOnMedia)
            Row(
                Modifier
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(Radius.large))
                    .background(Palette.playerBackground.copy(alpha = Opacity.glassPane))
                    .border(Layout.hairline, Palette.onPlayer.copy(alpha = Opacity.glassEdge), RoundedCornerShape(Radius.large))
                    .padding(Spacing.medium),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(Spacing.medium),
            ) {
                ArtworkImage(track.artworkUrl, Modifier.size(ArtworkSize.row), cornerRadius = Radius.small)
                Column(Modifier.weight(1f)) {
                    eyebrow?.let {
                        Text(it.uppercase(), style = MaterialTheme.typography.labelSmall, color = secondary, maxLines = 1)
                    }
                    Text(track.title, style = MaterialTheme.typography.titleMedium, color = Palette.onPlayer, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(track.artist, style = MaterialTheme.typography.bodyMedium, color = secondary, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                // Just the symbol: the pane around it is background enough.
                IconButton(onClick = onPlay, modifier = Modifier.size(TouchTarget.minimum)) {
                    Icon(Icons.Filled.PlayArrow, contentDescription = "Play ${track.title}", tint = Palette.onPlayer, modifier = Modifier.size(Layout.heroPlayIconSide))
                }
            }
        }
    }
}

@Composable
private fun Greeting(firstName: String?, isSignedIn: Boolean) {
    Text(
        greeting(if (isSignedIn) firstName else null),
        modifier = Modifier.padding(horizontal = Spacing.large).semantics { heading() },
        style = MaterialTheme.typography.headlineMedium,
    )
}

/** Everything below the hero. */
@Composable
private fun Shelves(isSignedIn: Boolean) {
    val home = LocalAppContainer.current.home
    if (isSignedIn) {
        PlaylistTiles()
        TrackShelf(
            title = "Liked Music",
            subtitle = "Songs you've liked on YouTube",
            state = home.liked,
            onRetry = { home.load(force = true) },
        )
        OnRepeatShelf()
        RecentlyAddedShelf(home)
        TrackShelf(
            title = "New From Your Subscriptions",
            subtitle = "Latest music from channels you follow",
            state = home.subscriptionUploads,
            onRetry = { home.load(force = true) },
        )
        TrendingShelf(isSignedIn = true)
    } else {
        Column(
            modifier = Modifier
                .padding(horizontal = Spacing.large)
                .fillMaxWidth()
                .background(MaterialTheme.colorScheme.surfaceVariant, RoundedCornerShape(Radius.large))
                .padding(Spacing.large),
            verticalArrangement = Arrangement.spacedBy(Spacing.medium),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Filled.AutoAwesome, contentDescription = null, tint = MaterialTheme.colorScheme.primary)
                Text("  Make Home Yours", style = MaterialTheme.typography.titleMedium)
            }
            Text(
                "Connect your YouTube account to see your liked music, your playlists and new releases from channels you subscribe to.",
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            ConnectAccountButton()
        }
        TrendingShelf(isSignedIn = false)
    }
}

private fun greeting(firstName: String?): String {
    val hour = Calendar.getInstance().get(Calendar.HOUR_OF_DAY)
    val salutation = when (hour) {
        in HomeContent.MORNING_START_HOUR until HomeContent.AFTERNOON_START_HOUR -> "Good morning"
        in HomeContent.AFTERNOON_START_HOUR until HomeContent.EVENING_START_HOUR -> "Good afternoon"
        else -> "Good evening"
    }
    return firstName?.let { "$salutation, $it" } ?: salutation
}

private val LoadState<*>.isPending: Boolean
    get() = this == LoadState.Idle || this == LoadState.Loading

/** A titled shelf of songs. Empty shelves disappear; failures show an inline error. The header's
 *  action plays every song in the shelf unless given another. Songs swipe sideways in columns of
 *  four, like an artist's Top Songs, unless `asCarousel`. */
@Composable
private fun TrackShelf(
    title: String,
    state: LoadState<List<Track>>,
    onRetry: () -> Unit,
    subtitle: String? = null,
    asCarousel: Boolean = false,
    actionTitle: String = "Play All",
    action: ((List<Track>) -> Unit)? = null,
) {
    val player = LocalPlayer.current
    when (state) {
        LoadState.Idle, LoadState.Loading -> Column(verticalArrangement = Arrangement.spacedBy(Spacing.medium)) {
            SectionHeader(title, Modifier.padding(horizontal = Spacing.large), subtitle = subtitle)
            ShelfLoading()
        }
        is LoadState.Failed -> Column(
            modifier = Modifier.padding(horizontal = Spacing.large),
            verticalArrangement = Arrangement.spacedBy(Spacing.medium),
        ) {
            SectionHeader(title, subtitle = subtitle)
            InlineError(state.error, onRetry)
        }
        is LoadState.Loaded -> if (state.value.isNotEmpty()) {
            val tracks = state.value
            Column(verticalArrangement = Arrangement.spacedBy(Spacing.medium)) {
                SectionHeader(
                    title,
                    Modifier.padding(start = Spacing.large, end = Spacing.small),
                    subtitle = subtitle,
                    actionTitle = actionTitle,
                    onAction = { action?.invoke(tracks) ?: player.play(tracks) },
                )
                if (asCarousel) {
                    TrackCarousel(tracks) { index -> player.play(tracks, index) }
                } else {
                    SongColumns(tracks.take(Layout.songColumnsShown)) { index, track ->
                        TrackRow(track, isCurrent = track.isSameSong(player.currentTrack), onClick = { player.play(tracks, index) })
                    }
                }
            }
        }
    }
}

/** The chart, for everyone. Signed in it's a bonus, so a problem just hides it; signed out
 *  without an API key, the connect prompt already explains what's missing. */
@Composable
private fun TrendingShelf(isSignedIn: Boolean) {
    val discover = LocalAppContainer.current.discover
    val router = LocalRouter.current
    val trending = discover.trending
    if (trending is LoadState.Failed && (isSignedIn || trending.error.offersAccountConnection)) return
    val preview = when (trending) {
        is LoadState.Loaded -> LoadState.Loaded(trending.value.take(HomeContent.TRENDING_PREVIEW_COUNT))
        else -> trending
    }
    TrackShelf(
        title = "Trending Now",
        subtitle = discover.chartDescription,
        state = preview,
        onRetry = discover::reload,
        asCarousel = true,
        actionTitle = "See All",
        action = { router.select(AppTab.Discover) },
    )
}

/** The songs played most often lately. */
@Composable
private fun OnRepeatShelf() {
    val recents = LocalAppContainer.current.recents
    val tracks = recents.plays
        .filter { it.playCount >= HomeContent.ON_REPEAT_MIN_PLAYS }
        .sortedByDescending { it.playCount }
        .take(Layout.songColumnsShown)
        .map { it.track }
    if (tracks.isEmpty()) return
    TrackShelf(
        title = "On Repeat",
        subtitle = "Songs you keep coming back to",
        state = LoadState.Loaded(tracks),
        onRetry = {},
    )
}

/** Shortcuts to the first few playlists, each tile tinted by its own blurred artwork. */
@Composable
private fun PlaylistTiles() {
    val container = LocalAppContainer.current
    val router = LocalRouter.current
    when (val state = container.library.playlists) {
        LoadState.Idle, LoadState.Loading -> Column(verticalArrangement = Arrangement.spacedBy(Spacing.medium)) {
            SectionHeader("Your Playlists", Modifier.padding(horizontal = Spacing.large))
            ShelfLoading()
        }
        is LoadState.Failed -> Column(
            modifier = Modifier.padding(horizontal = Spacing.large),
            verticalArrangement = Arrangement.spacedBy(Spacing.medium),
        ) {
            SectionHeader("Your Playlists")
            InlineError(state.error) { container.home.load(force = true) }
        }
        is LoadState.Loaded -> if (state.value.isNotEmpty()) {
            val shown = state.value.take(if (isWideWindow()) HomeContent.WIDE_QUICK_PICKS else HomeContent.QUICK_PICKS)
            Column(verticalArrangement = Arrangement.spacedBy(Spacing.medium)) {
                SectionHeader(
                    "Your Playlists",
                    Modifier.padding(start = Spacing.large, end = Spacing.small),
                    actionTitle = "See All",
                    onAction = { router.select(AppTab.Playlists) },
                )
                BoxWithConstraints(Modifier.padding(horizontal = Spacing.large)) {
                    val columns = ((maxWidth + Spacing.medium) / (Layout.quickTileMinWidth + Spacing.medium)).toInt().coerceAtLeast(1)
                    Column(verticalArrangement = Arrangement.spacedBy(Spacing.medium)) {
                        shown.chunked(columns).forEach { row ->
                            Row(horizontalArrangement = Arrangement.spacedBy(Spacing.medium)) {
                                row.forEach { playlist ->
                                    PlaylistTile(playlist, Modifier.weight(1f)) { router.push(Route.PlaylistDetail(playlist)) }
                                }
                                // Keeps the last row's tiles the same width as the rest.
                                repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                            }
                        }
                    }
                }
            }
        }
    }
}

/** A playlist shortcut: small artwork and its name on a wash of the artwork's own colors. */
@Composable
private fun PlaylistTile(playlist: Playlist, modifier: Modifier, onClick: () -> Unit) {
    Box(modifier.clip(RoundedCornerShape(Radius.medium)).clickable(onClick = onClick)) {
        BlurredArtwork(playlist.artworkUrl, BlurRadius.tile, Modifier.matchParentSize())
        Row(
            Modifier.padding(Spacing.small),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(Spacing.medium),
        ) {
            ArtworkImage(playlist.artworkUrl, Modifier.size(ArtworkSize.quickTile), cornerRadius = Radius.small)
            Text(
                playlist.title,
                modifier = Modifier.weight(1f),
                style = MaterialTheme.typography.titleSmall,
                color = Palette.onPlayer,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

/** The newest songs across the user's playlists: the very latest as a featured card, then the
 *  rest in columns. */
@Composable
private fun RecentlyAddedShelf(home: HomeModel) {
    val router = LocalRouter.current
    val player = LocalPlayer.current
    when (val state = home.recentlyAdded) {
        LoadState.Idle, LoadState.Loading -> Column(verticalArrangement = Arrangement.spacedBy(Spacing.medium)) {
            SectionHeader("Recently Added", Modifier.padding(horizontal = Spacing.large))
            ShelfLoading()
        }
        // A playlist problem already shows on the playlists shelf, so this one just stays hidden.
        is LoadState.Failed -> Unit
        is LoadState.Loaded -> state.value.firstOrNull()?.let { newest ->
            val tracks = state.value.map { it.track }
            val rest = state.value.drop(1).take(Layout.songColumnsShown)
            Column(verticalArrangement = Arrangement.spacedBy(Spacing.medium)) {
                SectionHeader(
                    "Recently Added",
                    Modifier.padding(start = Spacing.large, end = Spacing.small),
                    subtitle = "New in your playlists",
                    // Only when the shelf is hiding some songs.
                    actionTitle = if (state.value.size > rest.size + 1) "Show All" else null,
                    onAction = { router.push(Route.RecentlyAdded(state.value)) },
                )
                FeaturedTrackCard(newest, Modifier.padding(horizontal = Spacing.large)) { player.play(tracks) }
                if (rest.isNotEmpty()) {
                    SongColumns(rest.map { it.track }) { index, track ->
                        TrackRow(
                            track,
                            isCurrent = track.isSameSong(player.currentTrack),
                            onClick = { player.play(tracks, index + 1) },
                            subtitle = listOfNotNull(track.artist, relativeTime(rest[index].addedAt)).joinToString(" · "),
                        )
                    }
                }
            }
        }
    }
}

/** The newest song added, like an artist's Latest Release, set on its own blurred artwork. */
@Composable
private fun FeaturedTrackCard(entry: AddedTrack, modifier: Modifier, onPlay: () -> Unit) {
    val player = LocalPlayer.current
    val track = entry.track
    val secondary = Palette.onPlayer.copy(alpha = Opacity.secondaryOnMedia)
    Box(modifier.fillMaxWidth().clip(RoundedCornerShape(Radius.large)).clickable(onClick = onPlay)) {
        BlurredArtwork(track.artworkUrl, BlurRadius.card, Modifier.matchParentSize())
        Row(
            Modifier.padding(Spacing.large),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(Spacing.large),
        ) {
            ArtworkImage(track.largeArtworkUrl ?: track.artworkUrl, Modifier.size(ArtworkSize.latestRelease), cornerRadius = Radius.medium)
            Column(Modifier.weight(1f)) {
                Text("NEWEST ADDITION", style = MaterialTheme.typography.labelSmall, color = secondary)
                Text(
                    track.title,
                    style = MaterialTheme.typography.titleMedium,
                    color = if (track.isSameSong(player.currentTrack)) MaterialTheme.colorScheme.primary else Palette.onPlayer,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(track.artist, style = MaterialTheme.typography.bodyMedium, color = secondary, maxLines = 1, overflow = TextOverflow.Ellipsis)
                relativeTime(entry.addedAt)?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = secondary) }
            }
            Icon(Icons.Filled.PlayArrow, contentDescription = null, tint = Palette.onPlayer, modifier = Modifier.size(Layout.heroPlayIconSide))
        }
    }
}

/** "2 days ago", from YouTube's timestamp; nil if it can't be read. */
private fun relativeTime(isoTimestamp: String): String? = runCatching {
    DateUtils.getRelativeTimeSpanString(
        Instant.parse(isoTimestamp).toEpochMilli(),
        System.currentTimeMillis(),
        DateUtils.MINUTE_IN_MILLIS,
    ).toString()
}.getOrNull()

/** Every song recently added to the user's playlists, from Recently Added's Show All. */
@Composable
fun RecentlyAddedScreen(entries: List<AddedTrack>) {
    val player = LocalPlayer.current
    val tracks = entries.map { it.track }
    SubPage("Recently Added") {
        LazyColumn(contentPadding = PaddingValues(bottom = LocalBottomBarSpace.current)) {
            itemsIndexed(tracks, key = { index, track -> "$index#${track.id}" }) { index, track ->
                TrackRow(
                    track,
                    isCurrent = track.isSameSong(player.currentTrack),
                    onClick = { player.play(tracks, index) },
                    subtitle = listOfNotNull(track.artist, relativeTime(entries[index].addedAt)).joinToString(" · "),
                )
            }
        }
    }
}
