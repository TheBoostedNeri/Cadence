package com.nerijus.cadence.desktop

import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class WindowsMediaKeysTest {
    private val isWindows = System.getProperty("os.name").orEmpty().startsWith("Windows")

    @Test
    fun receivesAMediaKeyAndLetsGoOfThem() {
        if (!isWindows) return
        val pressed = LinkedBlockingQueue<MediaKey>()
        val keys = WindowsMediaKeys { pressed += it }
        keys.start()
        try {
            if (MediaKey.Next !in keys.registered) {
                println("Another app holds the Next key")
                return
            }
            // A posted WM_HOTKEY rather than a real key press, which would reach another app's
            // player if anything took the key first.
            keys.deliver(MediaKey.Next)
            keys.deliver(MediaKey.PlayPause)
            assertEquals(MediaKey.Next, pressed.poll(5, TimeUnit.SECONDS))
            assertEquals(MediaKey.PlayPause, pressed.poll(5, TimeUnit.SECONDS))
        } finally {
            keys.stop()
        }
        assertTrue(keys.registered.isEmpty())
        // Stopping gave the keys back: they can be taken again.
        val again = WindowsMediaKeys { }
        again.start()
        assertTrue(MediaKey.Next in again.registered)
        again.stop()
    }

    @Test
    fun stoppingTwiceOrBeforeStartingIsHarmless() {
        val keys = WindowsMediaKeys { }
        keys.stop()
        keys.start()
        keys.stop()
        keys.stop()
    }
}
