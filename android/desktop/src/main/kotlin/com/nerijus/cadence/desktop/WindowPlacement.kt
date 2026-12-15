package com.nerijus.cadence.desktop

import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.WindowPlacement as Placement
import androidx.compose.ui.window.WindowPosition
import androidx.compose.ui.window.WindowState
import com.nerijus.cadence.storage.KeyValueStore
import java.awt.GraphicsEnvironment
import java.awt.Rectangle

/**
 * Where the window was when Cadence last closed, so it opens there again: its place and size in
 * dp, and whether it filled the screen. A window that would land off every screen, because a
 * monitor was unplugged or the layout changed, opens in the middle of the main one instead.
 */
data class WindowPlacement(
    val x: Int,
    val y: Int,
    val width: Int,
    val height: Int,
    val isMaximized: Boolean,
) {
    /** This placement, moved and shrunk if needed so its top edge is on one of [screens]. */
    fun fitted(screens: List<Rectangle>): WindowPlacement? {
        val width = width.coerceAtLeast(MIN_WIDTH)
        val height = height.coerceAtLeast(MIN_HEIGHT)
        // The title bar must be reachable, so the window can be dragged: some of its top edge
        // has to be on a screen.
        val titleBar = Rectangle(x, y, width, TITLE_BAR_HEIGHT)
        val screen = screens.firstOrNull { it.intersection(titleBar).let { area -> area.width >= MIN_VISIBLE && area.height > 0 } }
            ?: return null
        return copy(
            x = x,
            y = y.coerceIn(screen.y, screen.y + screen.height - TITLE_BAR_HEIGHT),
            width = width.coerceAtMost(maxOf(screen.width, MIN_WIDTH)),
            height = height.coerceAtMost(maxOf(screen.height, MIN_HEIGHT)),
        )
    }

    fun save(store: KeyValueStore) = store.edit {
        putString(X, x.toString())
        putString(Y, y.toString())
        putString(WIDTH, width.toString())
        putString(HEIGHT, height.toString())
        putBoolean(MAXIMIZED, isMaximized)
    }

    companion object {
        const val DEFAULT_WIDTH = 1360
        const val DEFAULT_HEIGHT = 860
        private const val MIN_WIDTH = 480
        private const val MIN_HEIGHT = 360
        private const val TITLE_BAR_HEIGHT = 32
        private const val MIN_VISIBLE = 100

        private const val X = "x"
        private const val Y = "y"
        private const val WIDTH = "width"
        private const val HEIGHT = "height"
        private const val MAXIMIZED = "maximized"

        fun load(store: KeyValueStore): WindowPlacement? {
            fun int(key: String) = store.getString(key)?.toIntOrNull()
            return WindowPlacement(
                x = int(X) ?: return null,
                y = int(Y) ?: return null,
                width = int(WIDTH) ?: return null,
                height = int(HEIGHT) ?: return null,
                isMaximized = store.getBoolean(MAXIMIZED, false),
            )
        }

        /** The screens' usable areas (without the taskbar), in dp, as AWT measures them. */
        fun screens(): List<Rectangle> = runCatching {
            val environment = GraphicsEnvironment.getLocalGraphicsEnvironment()
            environment.screenDevices.map { device ->
                val configuration = device.defaultConfiguration
                val insets = java.awt.Toolkit.getDefaultToolkit().getScreenInsets(configuration)
                val bounds = configuration.bounds
                Rectangle(
                    bounds.x + insets.left,
                    bounds.y + insets.top,
                    bounds.width - insets.left - insets.right,
                    bounds.height - insets.top - insets.bottom,
                )
            }
        }.getOrDefault(emptyList())

        /** The default size in the middle of [screen], or at the origin without one. */
        fun centered(screen: Rectangle?): WindowPlacement {
            val width = minOf(DEFAULT_WIDTH, screen?.width ?: DEFAULT_WIDTH)
            val height = minOf(DEFAULT_HEIGHT, screen?.height ?: DEFAULT_HEIGHT)
            return WindowPlacement(
                x = screen?.let { it.x + (it.width - width) / 2 } ?: 0,
                y = screen?.let { it.y + (it.height - height) / 2 } ?: 0,
                width = width,
                height = height,
                isMaximized = false,
            )
        }

        /** The window's state to open with: the saved placement if it still fits, else the default. */
        fun initialState(store: KeyValueStore): WindowState {
            val saved = load(store)?.fitted(screens())
            return if (saved == null) {
                WindowState(
                    position = WindowPosition.PlatformDefault,
                    size = DpSize(DEFAULT_WIDTH.dp, DEFAULT_HEIGHT.dp),
                )
            } else {
                WindowState(
                    placement = if (saved.isMaximized) Placement.Maximized else Placement.Floating,
                    position = WindowPosition(saved.x.dp, saved.y.dp),
                    size = DpSize(saved.width.dp, saved.height.dp),
                )
            }
        }

        /**
         * The placement to save from [state]. A maximized window keeps the place and size it had
         * before, so un-maximizing it next time puts it back where it was.
         */
        fun of(state: WindowState, previous: WindowPlacement?): WindowPlacement? {
            if (state.placement == Placement.Fullscreen) return previous
            if (state.placement == Placement.Maximized) {
                return (previous ?: centered(screens().firstOrNull())).copy(isMaximized = true)
            }
            val position = state.position as? WindowPosition.Absolute ?: return previous
            return WindowPlacement(
                x = position.x.value.toInt(),
                y = position.y.value.toInt(),
                width = state.size.width.value.toInt(),
                height = state.size.height.value.toInt(),
                isMaximized = false,
            )
        }
    }
}
