package com.nerijus.cadence.images

import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.ImageBitmap

/** Downloads and caches artwork, scaled down to about the size it's shown at. Each platform has its own. */
interface ArtworkLoader {
    /** The image if it's already in memory, so it shows without a flash of the placeholder. */
    fun cached(url: String, sizePx: Int): ImageBitmap?

    /** The image, downloaded if needed, or null when it can't be had. */
    suspend fun load(url: String, sizePx: Int): ImageBitmap?
}

val LocalArtworkLoader = staticCompositionLocalOf<ArtworkLoader> { error("No ArtworkLoader provided") }
