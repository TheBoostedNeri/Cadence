package com.nerijus.cadence.designsystem.components

import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.RenderEffect
import androidx.compose.ui.unit.IntSize

/** Runs [VARIABLE_BLUR] across then down, for a hero's progressive blur. */
interface ProgressiveBlurEffect {
    /** The effect for artwork of [size], blurring up to [radiusPx] at the bottom. */
    fun make(size: IntSize, radiusPx: Float): RenderEffect
}

/** The progressive blur where the platform can run shaders on a layer: Android 13 and later, and
 *  desktop. Null elsewhere. */
@Composable
internal expect fun rememberProgressiveBlurEffect(): ProgressiveBlurEffect?
