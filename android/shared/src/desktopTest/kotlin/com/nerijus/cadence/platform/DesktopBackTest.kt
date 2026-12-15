package com.nerijus.cadence.platform

import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class DesktopBackTest {
    private val added = mutableListOf<DesktopBack.Handler>()

    private fun handler(enabled: Boolean = true, onBack: () -> Unit) =
        DesktopBack.Handler(enabled, onBack).also { DesktopBack.add(it); added += it }

    @AfterTest
    fun removeHandlers() = added.forEach(DesktopBack::remove)

    @Test
    fun nothingToGoBackTo() {
        assertFalse(DesktopBack.back())
    }

    @Test
    fun newestEnabledHandlerGoesBack() {
        val calls = mutableListOf<String>()
        handler { calls += "tab" }
        handler { calls += "now playing" }
        handler(enabled = false) { calls += "disabled" }

        assertTrue(DesktopBack.back())
        assertEquals(listOf("now playing"), calls)
    }

    @Test
    fun removedHandlerNoLongerGoesBack() {
        val calls = mutableListOf<String>()
        handler { calls += "tab" }
        val settings = handler { calls += "settings" }
        DesktopBack.remove(settings)

        DesktopBack.back()
        assertEquals(listOf("tab"), calls)
    }
}
