package com.nerijus.cadence.designsystem.components

import android.graphics.RenderEffect
import android.graphics.RuntimeShader
import android.os.Build
import androidx.annotation.RequiresApi
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.blur
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.asComposeRenderEffect
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.layout
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntSize
import androidx.core.view.WindowCompat
import com.nerijus.cadence.app.findActivity
import com.nerijus.cadence.designsystem.BlurRadius
import com.nerijus.cadence.designsystem.Elevation
import com.nerijus.cadence.designsystem.Layout
import com.nerijus.cadence.designsystem.Opacity
import com.nerijus.cadence.designsystem.Palette
import com.nerijus.cadence.designsystem.Radius

// Home's and an artist's hero, as on iPhone (ArtworkView.swift's heroArtwork and heroSheet).

/**
 * A hero header: the artwork edge to edge, sharp at the top and blurring progressively toward
 * the bottom, where `content` (a greeting, an artist's name) sits on a darkening. The page below
 * goes in a `HeroSheet`, which rises over the hero's bottom edge, so keep `content` clear of the
 * bottom by `Layout.heroSheetOverlap`. `scrolledPx` is how far the hero has scrolled up; the
 * artwork holds back by `parallaxRate` of it, so the sheet slides up over the artwork.
 */
@Composable
fun Hero(
    artworkUrl: String?,
    height: Dp,
    modifier: Modifier = Modifier,
    scrolledPx: () -> Float = { 0f },
    parallaxRate: Float = 0f,
    content: @Composable BoxScope.() -> Unit,
) {
    Box(modifier.fillMaxWidth().height(height)) {
        // Read while drawing, so scrolling moves the artwork without recomposing the hero.
        val parallax = Modifier.graphicsLayer { translationY = scrolledPx().coerceAtLeast(0f) * parallaxRate }
        ProgressivelyBlurredArtwork(artworkUrl, Modifier.matchParentSize().then(parallax))
        // Darkest behind the text, then easing off toward the sheet's edge.
        Box(
            Modifier
                .matchParentSize()
                .then(parallax)
                .background(
                    Brush.verticalGradient(
                        Layout.heroSharpFadeStart to Color.Transparent,
                        Layout.heroScrimPeak to Palette.playerBackground.copy(alpha = Opacity.scrim),
                        1f to Palette.playerBackground.copy(alpha = Opacity.heroBottomDim),
                    ),
                ),
        )
        Box(Modifier.matchParentSize(), contentAlignment = Alignment.BottomStart, content = content)
    }
}

/**
 * The page below a hero, on a sheet with rounded top corners that rises over the hero's bottom
 * edge, so the artwork ends cleanly instead of fading through gray into the page.
 */
@Composable
fun HeroSheet(modifier: Modifier = Modifier, color: Color, content: @Composable () -> Unit) {
    val shape = RoundedCornerShape(topStart = Radius.xLarge, topEnd = Radius.xLarge)
    Box(
        modifier
            .fillMaxWidth()
            // Laid out shorter by the overlap and drawn that much higher, over the hero.
            .layout { measurable, constraints ->
                val overlap = Layout.heroSheetOverlap.roundToPx()
                val placeable = measurable.measure(constraints)
                layout(placeable.width, (placeable.height - overlap).coerceAtLeast(0)) {
                    placeable.place(0, -overlap)
                }
            }
            .shadow(Elevation.sheet, shape, clip = false)
            .background(color, shape),
    ) {
        content()
    }
}

/** Artwork blurred into a wash of its colors and dimmed, so white text reads on top. Android 12
 *  and later blur it; earlier versions show it dimmed more. */
@Composable
fun BlurredArtwork(url: String?, radius: Dp, modifier: Modifier = Modifier) {
    val canBlur = Build.VERSION.SDK_INT >= Build.VERSION_CODES.S
    Box(modifier.background(Palette.playerBackground)) {
        ArtworkImage(url, Modifier.matchParentSize().blur(radius))
        Box(
            Modifier
                .matchParentSize()
                .background(Palette.playerBackground.copy(alpha = if (canBlur) Opacity.blurredArtworkDim else Opacity.backdropDim)),
        )
    }
}

/** Light status bar icons while `isOver` says the hero is under them, as over dark artwork. */
@Composable
fun LightStatusBarIconsOverHero(isOver: Boolean) {
    val view = LocalView.current
    DisposableEffect(view, isOver) {
        val window = view.context.findActivity()?.window ?: return@DisposableEffect onDispose {}
        val controller = WindowCompat.getInsetsController(window, view)
        val wereDark = controller.isAppearanceLightStatusBars
        if (isOver) controller.isAppearanceLightStatusBars = false
        onDispose { controller.isAppearanceLightStatusBars = wereDark }
    }
}

/**
 * The artwork with its lower part blurred progressively: none above `Layout.heroSharpFadeStart`,
 * rising to `BlurRadius.backdrop` at `Layout.heroSharpFadeEnd`. Android 13 and later run the
 * `VARIABLE_BLUR` shader, across then down, as the iPhone app does in Metal; Android 12 fades the
 * sharp artwork into a blurred copy; earlier versions show it sharp, under the darkening.
 */
@Composable
private fun ProgressivelyBlurredArtwork(url: String?, modifier: Modifier) {
    when {
        Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU -> {
            val blurPx = with(LocalDensity.current) { BlurRadius.backdrop.toPx() }
            val effect = remember { ProgressiveBlurEffect() }
            var size by remember { mutableStateOf(IntSize.Zero) }
            ArtworkImage(
                url,
                modifier
                    .onSizeChanged { size = it }
                    .graphicsLayer {
                        if (size != IntSize.Zero) renderEffect = effect.make(size, blurPx).asComposeRenderEffect()
                        clip = true
                    },
            )
        }
        Build.VERSION.SDK_INT >= Build.VERSION_CODES.S -> Box(modifier) {
            ArtworkImage(url, Modifier.matchParentSize().blur(BlurRadius.backdrop))
            ArtworkImage(
                url,
                Modifier
                    .matchParentSize()
                    .graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }
                    .drawWithContent {
                        drawContent()
                        drawRect(
                            Brush.verticalGradient(
                                Layout.heroSharpFadeStart to Color.Black,
                                Layout.heroSharpFadeEnd to Color.Transparent,
                            ),
                            blendMode = BlendMode.DstIn,
                        )
                    },
            )
        }
        else -> ArtworkImage(url, modifier)
    }
}

@RequiresApi(Build.VERSION_CODES.TIRAMISU)
private class ProgressiveBlurEffect {
    private val across = RuntimeShader(VARIABLE_BLUR)
    private val down = RuntimeShader(VARIABLE_BLUR)

    fun make(size: IntSize, radiusPx: Float): RenderEffect {
        fun configure(shader: RuntimeShader, x: Float, y: Float, saturationBoost: Float) = shader.apply {
            setFloatUniform("size", size.width.toFloat(), size.height.toFloat())
            setFloatUniform("start", Layout.heroSharpFadeStart)
            setFloatUniform("end", Layout.heroSharpFadeEnd)
            setFloatUniform("maxRadius", radiusPx)
            setFloatUniform("direction", x, y)
            setFloatUniform("saturationBoost", saturationBoost)
        }
        val first = RenderEffect.createRuntimeShaderEffect(configure(across, 1f, 0f, 0f), "content")
        val second = RenderEffect.createRuntimeShaderEffect(configure(down, 0f, 1f, BlurRadius.heroSaturationBoost), "content")
        // The first argument runs on the result of the second.
        return RenderEffect.createChainEffect(second, first)
    }
}

/**
 * One pass of a Gaussian blur whose radius grows down the view, for a progressive blur, the same
 * as the iPhone app's VariableBlur.metal. Run twice, across then down: the two passes together
 * make a full blur in far fewer samples than one two-dimensional pass. `saturationBoost` deepens
 * the colors as the blur grows; only the second pass passes it.
 */
private const val VARIABLE_BLUR = """
uniform shader content;
uniform float2 size;
uniform float start;
uniform float end;
uniform float maxRadius;
uniform float2 direction;
uniform float saturationBoost;

const int TAPS_PER_SIDE = 16;

half4 main(float2 position) {
    float progress = smoothstep(start, end, position.y / max(size.y, 1.0));
    float radius = maxRadius * progress;
    if (radius < 0.5) {
        return content.eval(position);
    }
    half4 total = half4(0.0);
    float weightTotal = 0.0;
    for (int i = -TAPS_PER_SIDE; i <= TAPS_PER_SIDE; i++) {
        float t = float(i) / float(TAPS_PER_SIDE);
        // Weights fall to about 2% at the edge of the radius.
        float weight = exp(-4.0 * t * t);
        // Clamped to the view, so the edges don't fade toward transparent.
        float2 samplePosition = clamp(position + direction * (t * radius), float2(0.5), size - 0.5);
        total += content.eval(samplePosition) * half(weight);
        weightTotal += weight;
    }
    half4 color = total / half(weightTotal);
    if (saturationBoost > 0.0) {
        half luminance = dot(color.rgb, half3(0.2126, 0.7152, 0.0722));
        half amount = half(1.0 + saturationBoost * progress);
        color.rgb = clamp(mix(half3(luminance), color.rgb, amount), half3(0.0), half3(color.a));
    }
    return color;
}
"""
