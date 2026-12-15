package com.nerijus.cadence.desktop.spike

import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.BlurEffect
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.ColorMatrix
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.RenderEffect
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.TileMode
import androidx.compose.ui.graphics.addOutline
import androidx.compose.ui.graphics.asComposeRenderEffect
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.layer.GraphicsLayer
import androidx.compose.ui.graphics.layer.drawLayer
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.unit.IntSize
import org.jetbrains.skia.ImageFilter
import org.jetbrains.skia.RuntimeEffect
import org.jetbrains.skia.RuntimeShaderBuilder

/**
 * What glass shows through it: the stage, recorded as it draws. Compose has no backdrop blur of
 * its own, so as on Android each piece of glass draws this recording again, blurred or bent,
 * inside its own shape and lined up with the stage behind it.
 */
class Backdrop internal constructor(internal val page: GraphicsLayer, internal val frosted: GraphicsLayer) {
    internal var origin by mutableStateOf(Offset.Zero)
}

@Composable
fun rememberBackdrop(blurRadiusPx: Float): Backdrop {
    val page = rememberGraphicsLayer()
    val frosted = rememberGraphicsLayer()
    return remember(page, frosted, blurRadiusPx) {
        frosted.renderEffect = BlurEffect(blurRadiusPx, blurRadiusPx, TileMode.Clamp)
        // Glass lifts the colors behind it a little, as Liquid Glass does.
        frosted.colorFilter = ColorFilter.colorMatrix(ColorMatrix().apply { setToSaturation(1.5f) })
        Backdrop(page, frosted)
    }
}

/** Records what this draws for glass to show. */
fun Modifier.backdropSource(backdrop: Backdrop): Modifier = this
    .onGloballyPositioned { backdrop.origin = it.positionInRoot() }
    .drawWithContent {
        backdrop.page.record { this@drawWithContent.drawContent() }
        backdrop.frosted.record { drawLayer(backdrop.page) }
        drawLayer(backdrop.page)
    }

/** A slab of frosted glass: the blurred stage inside [shape], a faint tint and a lit rim. */
@Composable
fun Modifier.glass(backdrop: Backdrop, shape: Shape, tint: Color = Color.White.copy(alpha = 0.10f)): Modifier {
    var position by remember { mutableStateOf(Offset.Zero) }
    return this
        .onGloballyPositioned { position = it.positionInRoot() }
        .drawBehind {
            val outline = Path().apply { addOutline(shape.createOutline(size, layoutDirection, this@drawBehind)) }
            clipPath(outline) {
                translate(backdrop.origin.x - position.x, backdrop.origin.y - position.y) {
                    drawLayer(backdrop.frosted)
                }
                drawRect(tint)
            }
            drawPath(
                outline,
                Brush.verticalGradient(listOf(Color.White.copy(alpha = 0.45f), Color.White.copy(alpha = 0.06f))),
                style = Stroke(width = 1.2f * density),
            )
        }
}

/**
 * The liquid lens: the stage seen through a drop of glass at [lens] (in root coordinates),
 * magnified toward its middle and bent and split into colors at its rim. A Skia shader, the
 * counterpart of the Mac app's Metal shaders.
 */
@Composable
fun Modifier.liquidLens(backdrop: Backdrop, lens: () -> Rect, cornerRadiusPx: Float): Modifier {
    val layer = rememberGraphicsLayer()
    var position by remember { mutableStateOf(Offset.Zero) }
    return this
        .onGloballyPositioned { position = it.positionInRoot() }
        .drawBehind {
            val area = lens()
            if (area.isEmpty) return@drawBehind
            val inPage = area.translate(-backdrop.origin)
            layer.renderEffect = Shaders.lens(inPage, cornerRadiusPx.coerceAtMost(area.minDimension / 2))
            layer.record(IntSize(backdrop.page.size.width, backdrop.page.size.height)) { drawLayer(backdrop.page) }
            val local = area.translate(-position)
            val outline = Path().apply {
                addRoundRect(androidx.compose.ui.geometry.RoundRect(local, androidx.compose.ui.geometry.CornerRadius(cornerRadiusPx)))
            }
            clipPath(outline) {
                translate(backdrop.origin.x - position.x, backdrop.origin.y - position.y) { drawLayer(layer) }
                drawRect(Color.White.copy(alpha = 0.06f))
            }
            drawPath(
                outline,
                Brush.verticalGradient(
                    listOf(Color.White.copy(alpha = 0.7f), Color.White.copy(alpha = 0.1f)),
                    startY = local.top,
                    endY = local.bottom,
                ),
                style = Stroke(width = 1.5f * density),
            )
        }
}

/**
 * Blurs the top of this, growing toward the window's top edge, like Theatre Mode's top bar:
 * sharp below [clearAtPx], fully blurred by [radiusPx] above [fullAtPx]. A port of the Mac
 * app's `variableBlur` Metal shader, in two passes, across then down.
 */
fun Modifier.topBlur(enabled: Boolean, fullAtPx: Float, clearAtPx: Float, radiusPx: Float): Modifier =
    graphicsLayer {
        renderEffect = if (enabled && size.width > 0f) Shaders.topBlur(size.height, fullAtPx, clearAtPx, radiusPx) else null
    }

private object Shaders {
    private val variableBlur = RuntimeEffect.makeForShader(
        """
        uniform shader content;
        uniform float fullAt;
        uniform float clearAt;
        uniform float maxRadius;
        uniform float2 direction;

        const int kTapsPerSide = 16;

        half4 main(float2 position) {
            float progress = 1.0 - smoothstep(fullAt, clearAt, position.y);
            float radius = maxRadius * progress;
            if (radius < 0.5) {
                return content.eval(position);
            }
            half4 total = half4(0.0);
            float weightTotal = 0.0;
            for (int i = -kTapsPerSide; i <= kTapsPerSide; i++) {
                float t = float(i) / float(kTapsPerSide);
                float weight = exp(-4.0 * t * t);
                total += content.eval(position + direction * (t * radius)) * half(weight);
                weightTotal += weight;
            }
            return total / half(weightTotal);
        }
        """.trimIndent()
    )

    private val lens = RuntimeEffect.makeForShader(
        """
        uniform shader content;
        uniform float4 rect;       // left, top, width, height
        uniform float cornerRadius;
        uniform float rim;         // how far in from the edge the glass bends light
        uniform float bend;        // how far light bends at the very edge, in pixels
        uniform float magnify;     // how much the middle is enlarged

        float roundedRectDistance(float2 p, float2 center, float2 halfSize, float r) {
            float2 q = abs(p - center) - (halfSize - r);
            return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
        }

        half4 main(float2 position) {
            float2 center = rect.xy + rect.zw * 0.5;
            float inside = roundedRectDistance(position, center, rect.zw * 0.5, cornerRadius);
            if (inside > 0.0) {
                return content.eval(position);
            }
            // 1 at the rim, 0 once `rim` pixels in.
            float edge = clamp(1.0 + inside / rim, 0.0, 1.0);
            float2 fromCenter = position - center;
            float2 normal = normalize(fromCenter + float2(0.0001));
            float2 source = center + fromCenter / magnify - normal * (edge * edge * bend);
            float2 split = normal * edge * edge * 2.0;
            half4 color;
            color.r = content.eval(source + split).r;
            color.g = content.eval(source).g;
            color.b = content.eval(source - split).b;
            color.a = 1.0;
            // A highlight along the top rim, as light catches glass.
            float sheen = edge * edge * clamp(-normal.y, 0.0, 1.0) * 0.35;
            return half4(color.rgb + half3(sheen), 1.0);
        }
        """.trimIndent()
    )

    fun topBlur(height: Float, fullAt: Float, clearAt: Float, radius: Float): RenderEffect {
        fun pass(dx: Float, dy: Float, input: ImageFilter?): ImageFilter {
            val builder = RuntimeShaderBuilder(variableBlur)
            builder.uniform("fullAt", fullAt)
            builder.uniform("clearAt", clearAt.coerceAtMost(height))
            builder.uniform("maxRadius", radius)
            builder.uniform("direction", dx, dy)
            return ImageFilter.makeRuntimeShader(builder, "content", input)
        }
        return pass(0f, 1f, pass(1f, 0f, null)).asComposeRenderEffect()
    }

    fun lens(rect: Rect, cornerRadius: Float): RenderEffect {
        val builder = RuntimeShaderBuilder(lens)
        builder.uniform("rect", rect.left, rect.top, rect.width, rect.height)
        builder.uniform("cornerRadius", cornerRadius)
        builder.uniform("rim", (rect.minDimension * 0.35f).coerceAtLeast(1f))
        builder.uniform("bend", rect.minDimension * 0.18f)
        builder.uniform("magnify", 1.12f)
        return ImageFilter.makeRuntimeShader(builder, "content", null).asComposeRenderEffect()
    }
}
