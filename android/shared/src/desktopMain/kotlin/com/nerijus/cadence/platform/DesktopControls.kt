package com.nerijus.cadence.platform

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.setValue

/**
 * Back on desktop: the window sends Escape and the mouse's back button here, and the newest
 * enabled [BackHandler] gets it, as Android's newest callback does.
 */
object DesktopBack {
    internal class Handler(var enabled: Boolean, var onBack: () -> Unit)

    private val handlers = mutableListOf<Handler>()

    internal fun add(handler: Handler) {
        handlers += handler
    }

    internal fun remove(handler: Handler) {
        handlers -= handler
    }

    /** Goes back, and returns whether anything did. */
    fun back(): Boolean {
        val handler = handlers.lastOrNull { it.enabled } ?: return false
        handler.onBack()
        return true
    }
}

/** The app's own volume, from 0 to 1, for YouTube's player and downloaded songs alike. Windows
 *  keeps the system volume separately. */
object DesktopVolume {
    var level by mutableFloatStateOf(1f)
        private set

    private val listeners = mutableListOf<(Float) -> Unit>()

    fun set(level: Float) {
        this.level = level.coerceIn(0f, 1f)
        listeners.forEach { it(this.level) }
    }

    /** Calls [listener] with each new level, and now with the current one. */
    fun observe(listener: (Float) -> Unit) {
        listeners += listener
        listener(level)
    }
}
