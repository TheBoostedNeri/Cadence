package com.nerijus.cadence.desktop.spike

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.focusable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.input.pointer.PointerEventType
import androidx.compose.ui.input.pointer.onPointerEvent
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.util.lerp
import com.nerijus.cadence.desktop.browser.OffscreenPlayer
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlin.math.abs
import kotlin.math.roundToInt

/** Music videos to step through; any embeddable video works. */
private val testVideos = listOf("dQw4w9WgXcQ", "9bZkp7q19f0", "kJQP7kiw5Fk", "JGwWNGJdvx8")

private enum class DockButton(val label: String) { Previous("⏮"), PlayPause("⏯"), Next("⏭"), Move("Move video"), Blur("Top blur") }

/**
 * A test of Theatre Mode's look on Compose Desktop: the YouTube video drawn from Chromium's
 * frames, scaled, moved and rounded on springs, under a progressive top blur, with a slab of
 * glass and a liquid lens over it. The numbers at the bottom left say how fast it all runs.
 *
 * Keys: ← → move the lens, Return presses, Space plays and pauses, M moves the video, B blurs,
 * D runs the demo.
 */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
fun TheatreSpike(player: OffscreenPlayer) {
    val density = LocalDensity.current
    val backdrop = rememberBackdrop(blurRadiusPx = with(density) { 28.dp.toPx() })
    var videoIndex by remember { mutableIntStateOf(0) }
    var isCornered by remember { mutableStateOf(false) }
    var isTopBlurOn by remember { mutableStateOf(true) }
    var focus by remember { mutableStateOf(DockButton.PlayPause) }
    val buttonBounds = remember { mutableStateMapOf<DockButton, Rect>() }
    val focusRequester = remember { FocusRequester() }

    LaunchedEffect(player.isReady, videoIndex) {
        if (player.isReady) player.load(testVideos[videoIndex])
    }
    LaunchedEffect(Unit) { focusRequester.requestFocus() }

    fun press(button: DockButton) {
        focus = button
        when (button) {
            DockButton.Previous -> videoIndex = (videoIndex + testVideos.size - 1) % testVideos.size
            DockButton.PlayPause -> player.togglePlayback()
            DockButton.Next -> videoIndex = (videoIndex + 1) % testVideos.size
            DockButton.Move -> isCornered = !isCornered
            DockButton.Blur -> isTopBlurOn = !isTopBlurOn
        }
    }

    // The demo steps through everything by itself: set CADENCE_DEMO=1, or press D.
    var isDemoOn by remember { mutableStateOf(System.getenv("CADENCE_DEMO") == "1") }
    LaunchedEffect(isDemoOn) {
        if (!isDemoOn) return@LaunchedEffect
        val steps: List<() -> Unit> = listOf(
            { focus = DockButton.Next },
            { focus = DockButton.Move },
            { press(DockButton.Move) },
            { focus = DockButton.Previous },
            { press(DockButton.Move) },
            { focus = DockButton.PlayPause },
            { press(DockButton.PlayPause) },
            { focus = DockButton.Blur },
            { press(DockButton.PlayPause) },
        )
        while (true) {
            for (step in steps) {
                delay(1_800)
                step()
            }
        }
    }

    // The lens springs to the focus, stretching along the way like a drop.
    val lensX = remember { Animatable(0f) }
    val lensWidth = remember { Animatable(0f) }
    var lensY by remember { mutableStateOf(0f) }
    var lensHeight by remember { mutableStateOf(0f) }
    LaunchedEffect(focus, buttonBounds[focus]) {
        val target = buttonBounds[focus] ?: return@LaunchedEffect
        lensY = target.top
        lensHeight = target.height
        if (lensWidth.value == 0f) {
            lensX.snapTo(target.left)
            lensWidth.snapTo(target.width)
            return@LaunchedEffect
        }
        launch { lensWidth.animateTo(target.width, spring(dampingRatio = 0.7f, stiffness = 380f)) }
        lensX.animateTo(target.left, spring(dampingRatio = 0.62f, stiffness = 300f))
    }
    val lensRect = {
        val stretch = (abs(lensX.velocity) * 0.018f).coerceAtMost(lensHeight * 0.9f)
        Rect(
            offset = Offset(lensX.value - stretch / 2, lensY + stretch * 0.12f),
            size = Size(lensWidth.value + stretch, (lensHeight - stretch * 0.24f).coerceAtLeast(1f)),
        )
    }

    Box(
        Modifier
            .fillMaxSize()
            .background(Color.Black)
            .focusRequester(focusRequester)
            .focusable()
            .onPreviewKeyEvent { event ->
                if (event.type != KeyEventType.KeyDown) return@onPreviewKeyEvent false
                val buttons = DockButton.entries
                when (event.key) {
                    Key.DirectionLeft -> focus = buttons[(focus.ordinal - 1).coerceAtLeast(0)]
                    Key.DirectionRight -> focus = buttons[(focus.ordinal + 1).coerceAtMost(buttons.lastIndex)]
                    Key.Enter -> press(focus)
                    Key.Spacebar -> player.togglePlayback()
                    Key.M -> isCornered = !isCornered
                    Key.B -> isTopBlurOn = !isTopBlurOn
                    Key.D -> isDemoOn = !isDemoOn
                    else -> return@onPreviewKeyEvent false
                }
                true
            },
    ) {
        // The stage: everything glass shows through.
        BoxWithConstraints(
            Modifier
                .fillMaxSize()
                .backdropSource(backdrop)
                .topBlur(
                    enabled = isTopBlurOn,
                    fullAtPx = with(density) { 24.dp.toPx() },
                    clearAtPx = with(density) { 120.dp.toPx() },
                    radiusPx = with(density) { 22.dp.toPx() },
                ),
        ) {
            DriftingColors()
            val area = with(density) { Size(maxWidth.toPx(), maxHeight.toPx()) }
            VideoStage(player, area, isCornered)
        }

        TopBar(Modifier.align(Alignment.TopStart))

        Row(
            Modifier
                .align(Alignment.BottomCenter)
                .padding(bottom = 40.dp)
                .glass(backdrop, RoundedCornerShape(34.dp))
                .liquidLens(backdrop, lensRect, cornerRadiusPx = with(density) { 26.dp.toPx() })
                .padding(horizontal = 14.dp, vertical = 12.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            DockButton.entries.forEach { button ->
                val label = when {
                    button == DockButton.PlayPause -> if (player.isPlaying) "Pause" else "Play"
                    button == DockButton.Blur -> if (isTopBlurOn) "Top blur on" else "Top blur off"
                    else -> button.label
                }
                Box(
                    Modifier
                        .height(52.dp)
                        .onGloballyPositioned { buttonBounds[button] = it.boundsInRoot() }
                        .onPointerEvent(PointerEventType.Enter) { focus = button }
                        .clickable(MutableInteractionSource(), indication = null) { press(button) }
                        .padding(horizontal = 22.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    BasicText(label, style = TextStyle(color = Color.White, fontSize = 17.sp, fontWeight = FontWeight.SemiBold))
                }
            }
        }

        Hud(player, Modifier.align(Alignment.BottomStart).padding(16.dp))
    }
}

/**
 * The video, drawn from Chromium's latest frame: centered on the stage, or tucked into the
 * corner, on a spring, and easing back a little while paused, as Theatre Mode's artwork does.
 */
@Composable
private fun VideoStage(player: OffscreenPlayer, area: Size, isCornered: Boolean) {
    val density = LocalDensity.current
    // The stage reaches down behind the dock, so the dock's glass shows the video through it.
    val stageBottom = area.height - with(density) { 72.dp.toPx() }
    val stageHeight = (area.width * 0.7f * 9f / 16f).coerceAtMost(stageBottom - with(density) { 96.dp.toPx() })
    val stageWidth = stageHeight * 16f / 9f
    val stage = Rect(Offset((area.width - stageWidth) / 2, stageBottom - stageHeight), Size(stageWidth, stageHeight))
    val cornerWidth = with(density) { 356.dp.toPx() }
    val corner = Rect(Offset(with(density) { 32.dp.toPx() }, with(density) { 32.dp.toPx() }), Size(cornerWidth, cornerWidth * 9f / 16f))

    // Chromium paints at the full stage size; smaller placements scale its frames down.
    LaunchedEffect(stage.width.roundToInt(), stage.height.roundToInt(), density.density) {
        player.resize(stage.width.roundToInt(), stage.height.roundToInt(), density.density.toDouble())
    }

    val move by animateFloatAsState(if (isCornered) 1f else 0f, spring(dampingRatio = 0.72f, stiffness = 170f))
    val pausedScale by animateFloatAsState(
        if (player.isPlaying) 1f else 0.9f,
        spring(dampingRatio = 0.6f, stiffness = Spring.StiffnessLow),
    )
    val left = lerp(stage.left, corner.left, move)
    val top = lerp(stage.top, corner.top, move)
    val width = lerp(stage.width, corner.width, move)
    val height = lerp(stage.height, corner.height, move)
    val radius = with(density) { lerp(28.dp.toPx(), 18.dp.toPx(), move) }

    Box(
        Modifier
            .offset { IntOffset(left.roundToInt(), top.roundToInt()) }
            .size(with(density) { width.toDp() }, with(density) { height.toDp() })
            .graphicsLayer {
                scaleX = pausedScale
                scaleY = pausedScale
            }
            .shadow(32.dp, RoundedCornerShape(with(density) { radius.toDp() }))
            .clip(RoundedCornerShape(with(density) { radius.toDp() }))
            .background(Color(0xFF111111)),
    ) {
        val frame = player.frame
        if (frame != null) {
            Canvas(Modifier.fillMaxSize()) {
                drawImage(
                    frame,
                    dstSize = IntSize(size.width.roundToInt(), size.height.roundToInt()),
                    filterQuality = FilterQuality.Medium,
                )
            }
        }
        val message = player.error ?: if (!player.isReady) "Starting YouTube's player…" else null
        if (message != null) {
            BasicText(message, Modifier.align(Alignment.Center), style = TextStyle(color = Color.White.copy(alpha = 0.7f), fontSize = 15.sp))
        }
    }
}

/** Theatre Mode's backdrop: the artwork's colors drifting behind everything. */
@Composable
private fun DriftingColors() {
    val drift = rememberInfiniteTransition()
    val phase by drift.animateFloat(0f, 1f, infiniteRepeatable(tween(14_000, easing = LinearEasing), RepeatMode.Reverse))
    Canvas(Modifier.fillMaxSize()) {
        drawRect(Color(0xFF0B0B14))
        val blobs = listOf(
            Triple(Color(0xFF6C3BFF), Offset(0.2f + 0.25f * phase, 0.3f), 0.55f),
            Triple(Color(0xFFFF3B7A), Offset(0.85f - 0.3f * phase, 0.25f + 0.2f * phase), 0.5f),
            Triple(Color(0xFF00B3A4), Offset(0.5f, 0.95f - 0.25f * phase), 0.6f),
        )
        blobs.forEach { (color, at, reach) ->
            val center = Offset(size.width * at.x, size.height * at.y)
            drawCircle(
                Brush.radialGradient(listOf(color.copy(alpha = 0.55f), Color.Transparent), center, size.maxDimension * reach),
                radius = size.maxDimension * reach,
                center = center,
            )
        }
    }
}

@Composable
private fun TopBar(modifier: Modifier) {
    Row(modifier.fillMaxWidth().padding(horizontal = 32.dp, vertical = 22.dp)) {
        BasicText("Cadence", style = TextStyle(color = Color.White, fontSize = 26.sp, fontWeight = FontWeight.Bold))
        BasicText(
            "   Theatre on Windows: a test",
            style = TextStyle(color = Color.White.copy(alpha = 0.6f), fontSize = 26.sp, fontWeight = FontWeight.Medium),
        )
    }
}

/** How fast Chromium hands over frames, and how fast Compose draws. */
@Composable
private fun Hud(player: OffscreenPlayer, modifier: Modifier) {
    var uiFramesPerSecond by remember { mutableIntStateOf(0) }
    LaunchedEffect(Unit) {
        var frames = 0
        var started = 0L
        while (true) {
            withFrameNanos { now ->
                if (started == 0L) started = now
                frames++
                if (now - started >= 1_000_000_000L) {
                    uiFramesPerSecond = frames
                    frames = 0
                    started = now
                }
            }
        }
    }
    val style = TextStyle(color = Color.White.copy(alpha = 0.75f), fontSize = 12.sp)
    Column(modifier.background(Color.Black.copy(alpha = 0.45f), RoundedCornerShape(10.dp)).padding(10.dp).width(230.dp)) {
        BasicText("Video frames: ${player.framesPerSecond}/s at ${player.frameSize}", style = style)
        BasicText("Copying a frame: ${"%.1f".format(player.copyMillis)} ms", style = style)
        BasicText("Compose frames: $uiFramesPerSecond/s", style = style)
        BasicText("Playback: ${"%.0f".format(player.currentTime)} / ${"%.0f".format(player.duration)} s", style = style)
    }
}
