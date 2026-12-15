package com.nerijus.cadence.desktop

import com.nerijus.cadence.storage.KeyValueStore
import java.awt.Rectangle
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class WindowPlacementTest {
    private val main = Rectangle(0, 0, 1920, 1040)
    private val left = Rectangle(-1280, 0, 1280, 984)

    @Test
    fun keepsAPlacementThatFits() {
        val placement = WindowPlacement(100, 80, 1200, 800, isMaximized = false)
        assertEquals(placement, placement.fitted(listOf(main)))
    }

    @Test
    fun dropsAPlacementOnAMonitorThatsGone() {
        val onLeft = WindowPlacement(-1000, 100, 900, 700, isMaximized = false)
        assertEquals(onLeft, onLeft.fitted(listOf(main, left)))
        assertNull(onLeft.fitted(listOf(main)))
    }

    @Test
    fun bringsTheTitleBarBackOnScreen() {
        val tooLow = WindowPlacement(200, 1030, 1000, 700, isMaximized = false)
        assertEquals(1040 - 32, tooLow.fitted(listOf(main))!!.y)
        // Only a sliver of the title bar on screen isn't enough to drag the window by.
        assertNull(WindowPlacement(1880, 100, 1000, 700, isMaximized = false).fitted(listOf(main)))
    }

    @Test
    fun shrinksToTheScreen() {
        val fitted = WindowPlacement(0, 0, 3000, 2000, isMaximized = true).fitted(listOf(main))!!
        assertEquals(listOf(1920, 1040, 1), listOf(fitted.width, fitted.height, if (fitted.isMaximized) 1 else 0))
    }

    @Test
    fun survivesTheStore() {
        val store = MemoryStore()
        assertNull(WindowPlacement.load(store))
        val placement = WindowPlacement(-40, 12, 1300, 820, isMaximized = true)
        placement.save(store)
        assertEquals(placement, WindowPlacement.load(store))
    }

    @Test
    fun centersTheDefaultSize() {
        assertEquals(WindowPlacement(280, 90, 1360, 860, isMaximized = false), WindowPlacement.centered(main))
        assertEquals(1280, WindowPlacement.centered(left).width)
    }

    private class MemoryStore : KeyValueStore {
        private val values = mutableMapOf<String, String>()
        override fun getString(key: String) = values[key]
        override fun putString(key: String, value: String) { values[key] = value }
        override fun getBoolean(key: String, default: Boolean) = values[key]?.toBooleanStrictOrNull() ?: default
        override fun putBoolean(key: String, value: Boolean) = putString(key, value.toString())
        override fun putFloat(key: String, value: Float) = putString(key, value.toString())
        override fun remove(key: String) { values.remove(key) }
        override fun floats() = emptyMap<String, Float>()
    }
}
