package com.nerijus.cadence.app

import android.os.Build
import androidx.compose.runtime.Composable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.BlurEffect
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.TileMode
import androidx.compose.ui.graphics.addOutline
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.graphics.layer.GraphicsLayer
import androidx.compose.ui.graphics.layer.drawLayer
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Dp
import com.nerijus.cadence.designsystem.BlurRadius

/**
 * What the floating tab bar and mini player blur behind them, like iOS 26's glass. The page is
 * recorded into a layer as it draws, then once more, blurred, into a second layer; each bar draws
 * the blurred copy inside its own shape, lined up with the page behind it. Compose has no
 * backdrop blur of its own. Android 12 and later only, where layers can blur.
 */
class BarBackdrop internal constructor(
    internal val page: GraphicsLayer,
    internal val blurred: GraphicsLayer,
) {
    /** Where the page sits on screen, to line the blur up with it. */
    internal var origin by mutableStateOf(Offset.Zero)
}

/** The backdrop the bars blur, or nil where they can't: before Android 12, and beside the rail. */
val LocalBarBackdrop = staticCompositionLocalOf<BarBackdrop?> { null }

/** How much of the bottom of a page the floating bars cover, so lists can end clear of them. */
val LocalBottomBarSpace = compositionLocalOf { Dp(0f) }

/** A backdrop for the bars, or nil before Android 12. */
@Composable
fun rememberBarBackdrop(): BarBackdrop? {
    if (Build.VERSION.SDK_INT < Build.VERSION_CODES.S) return null
    val page = rememberGraphicsLayer()
    val blurred = rememberGraphicsLayer()
    val radius = with(LocalDensity.current) { BlurRadius.bar.toPx() }
    return remember(page, blurred, radius) {
        blurred.renderEffect = BlurEffect(radius, radius, TileMode.Clamp)
        BarBackdrop(page, blurred)
    }
}

/** Records what this draws, the page, for the bars to blur. */
fun Modifier.barBackdropSource(backdrop: BarBackdrop?): Modifier {
    backdrop ?: return this
    return this
        .onGloballyPositioned { backdrop.origin = it.positionInRoot() }
        .drawWithContent {
            backdrop.page.record { this@drawWithContent.drawContent() }
            backdrop.blurred.record { drawLayer(backdrop.page) }
            drawLayer(backdrop.page)
        }
}

/** Draws the blurred page behind this, inside `shape`. */
@Composable
fun Modifier.barBackdrop(backdrop: BarBackdrop?, shape: Shape): Modifier {
    backdrop ?: return this
    var position by remember { mutableStateOf(Offset.Zero) }
    return this
        .onGloballyPositioned { position = it.positionInRoot() }
        .drawBehind {
            val clip = Path().apply { addOutline(shape.createOutline(size, layoutDirection, this@drawBehind)) }
            clipPath(clip) {
                translate(backdrop.origin.x - position.x, backdrop.origin.y - position.y) {
                    drawLayer(backdrop.blurred)
                }
            }
        }
}
