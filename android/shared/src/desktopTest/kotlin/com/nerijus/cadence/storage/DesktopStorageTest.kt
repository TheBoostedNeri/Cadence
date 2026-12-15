package com.nerijus.cadence.storage

import java.nio.file.Files
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class DesktopStorageTest {
    private val root = Files.createTempDirectory("cadence-storage").toFile()

    @AfterTest
    fun deleteRoot() {
        root.deleteRecursively()
    }

    @Test
    fun valuesSurviveAReload() {
        DesktopStorage(root).keyValueStore("settings").apply {
            putString("accent", "purple")
            putBoolean("autoplay", true)
            putFloat("track-1", 0.5f)
        }

        val reloaded = DesktopStorage(root).keyValueStore("settings")
        assertEquals("purple", reloaded.getString("accent"))
        assertTrue(reloaded.getBoolean("autoplay", default = false))
        assertEquals(mapOf("track-1" to 0.5f), reloaded.floats())
    }

    @Test
    fun missingValuesFallBack() {
        val store = DesktopStorage(root).keyValueStore("empty")
        assertNull(store.getString("nothing"))
        assertFalse(store.getBoolean("nothing", default = false))
        assertTrue(store.getBoolean("nothing", default = true))
        assertTrue(store.floats().isEmpty())
    }

    @Test
    fun editSavesItsChangesTogether() {
        DesktopStorage(root).keyValueStore("versions").edit {
            putString("a>video", "b")
            putString("b>song", "a")
            remove("missing")
        }

        val reloaded = DesktopStorage(root).keyValueStore("versions")
        assertEquals("b", reloaded.getString("a>video"))
        assertEquals("a", reloaded.getString("b>song"))
    }

    @Test
    fun removeDeletesAValue() {
        DesktopStorage(root).keyValueStore("offsets").apply {
            putFloat("track-1", 1.5f)
            remove("track-1")
        }

        assertTrue(DesktopStorage(root).keyValueStore("offsets").floats().isEmpty())
    }

    @Test
    fun storesAreKeptApart() {
        val storage = DesktopStorage(root)
        storage.keyValueStore("one").putString("key", "1")
        storage.keyValueStore("two").putString("key", "2")

        assertEquals("1", DesktopStorage(root).keyValueStore("one").getString("key"))
        assertEquals("2", DesktopStorage(root).keyValueStore("two").getString("key"))
    }
}
