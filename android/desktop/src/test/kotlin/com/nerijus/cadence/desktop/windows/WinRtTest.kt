package com.nerijus.cadence.desktop.windows

import java.util.HexFormat
import java.util.UUID
import kotlin.test.Test
import kotlin.test.assertEquals

class WinRtTest {
    @Test
    fun guidsAreLaidOutAsWindowsDoes() {
        // The first three groups are little-endian; the last eight bytes go in order.
        val bytes = WinRt.guidBytes(UUID.fromString("99fa3ff4-1742-42a6-902e-087d41f965ec"))
        assertEquals("f43ffa994217a642902e087d41f965ec", HexFormat.of().formatHex(bytes))
    }
}
