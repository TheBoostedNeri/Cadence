package com.nerijus.cadence.designsystem.components

import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.RenderEffect
import androidx.compose.ui.graphics.asComposeRenderEffect
import androidx.compose.ui.unit.IntSize
import com.nerijus.cadence.designsystem.BlurRadius
import com.nerijus.cadence.designsystem.Layout
import org.jetbrains.skia.ImageFilter
import org.jetbrains.skia.RuntimeEffect
import org.jetbrains.skia.RuntimeShaderBuilder

@Composable
internal actual fun rememberProgressiveBlurEffect(): ProgressiveBlurEffect? = remember { SkiaProgressiveBlur() }

/** The same SkSL as Android's, run by Skia directly. */
private class SkiaProgressiveBlur : ProgressiveBlurEffect {
    private val effect = RuntimeEffect.makeForShader(VARIABLE_BLUR)

    override fun make(size: IntSize, radiusPx: Float): RenderEffect {
        fun pass(x: Float, y: Float, saturationBoost: Float, input: ImageFilter?): ImageFilter {
            val shader = RuntimeShaderBuilder(effect).apply {
                uniform("size", size.width.toFloat(), size.height.toFloat())
                uniform("start", Layout.heroSharpFadeStart)
                uniform("end", Layout.heroSharpFadeEnd)
                uniform("maxRadius", radiusPx)
                uniform("direction", x, y)
                uniform("saturationBoost", saturationBoost)
            }
            return ImageFilter.makeRuntimeShader(shader, "content", input)
        }
        val across = pass(1f, 0f, 0f, null)
        return pass(0f, 1f, BlurRadius.heroSaturationBoost, across).asComposeRenderEffect()
    }
}
