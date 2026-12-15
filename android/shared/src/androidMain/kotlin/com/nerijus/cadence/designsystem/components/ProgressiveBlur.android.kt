package com.nerijus.cadence.designsystem.components

import android.graphics.RuntimeShader
import android.os.Build
import androidx.annotation.RequiresApi
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.RenderEffect
import androidx.compose.ui.graphics.asComposeRenderEffect
import androidx.compose.ui.unit.IntSize
import com.nerijus.cadence.designsystem.BlurRadius
import com.nerijus.cadence.designsystem.Layout
import android.graphics.RenderEffect as AndroidRenderEffect

@Composable
internal actual fun rememberProgressiveBlurEffect(): ProgressiveBlurEffect? {
    if (Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) return null
    return remember { AndroidProgressiveBlur() }
}

@RequiresApi(Build.VERSION_CODES.TIRAMISU)
private class AndroidProgressiveBlur : ProgressiveBlurEffect {
    private val across = RuntimeShader(VARIABLE_BLUR)
    private val down = RuntimeShader(VARIABLE_BLUR)

    override fun make(size: IntSize, radiusPx: Float): RenderEffect {
        fun configure(shader: RuntimeShader, x: Float, y: Float, saturationBoost: Float) = shader.apply {
            setFloatUniform("size", size.width.toFloat(), size.height.toFloat())
            setFloatUniform("start", Layout.heroSharpFadeStart)
            setFloatUniform("end", Layout.heroSharpFadeEnd)
            setFloatUniform("maxRadius", radiusPx)
            setFloatUniform("direction", x, y)
            setFloatUniform("saturationBoost", saturationBoost)
        }
        val first = AndroidRenderEffect.createRuntimeShaderEffect(configure(across, 1f, 0f, 0f), "content")
        val second = AndroidRenderEffect.createRuntimeShaderEffect(configure(down, 0f, 1f, BlurRadius.heroSaturationBoost), "content")
        // The first argument runs on the result of the second.
        return AndroidRenderEffect.createChainEffect(second, first).asComposeRenderEffect()
    }
}
