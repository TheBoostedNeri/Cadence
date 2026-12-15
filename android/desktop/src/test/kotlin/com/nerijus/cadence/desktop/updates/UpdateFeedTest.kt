package com.nerijus.cadence.desktop.updates

import java.io.File
import java.nio.file.Files
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class UpdateFeedTest {
    private val hash = "a".repeat(64)
    private fun feed(url: String = "${WindowsRelease.DOWNLOAD_PREFIX}v0.6.0/Cadence-0.6.0.msi", version: String = "0.6.0", sha: String = hash, size: Long = 10) =
        """{"version":"$version","url":"$url","size":$size,"sha256":"$sha","notes":"https://github.com/TheBoostedNeri/Cadence/releases/tag/v$version"}"""

    @Test
    fun readsARelease() {
        val release = assertNotNull(WindowsRelease.parse(feed()))
        assertEquals("0.6.0", release.version)
        assertEquals(10, release.size)
        assertEquals("https://github.com/TheBoostedNeri/Cadence/releases/tag/v0.6.0", release.notes)
    }

    @Test
    fun refusesInstallersFromAnywhereElse() {
        assertNull(WindowsRelease.parse(feed(url = "https://example.com/Cadence-0.6.0.msi")))
        assertNull(WindowsRelease.parse(feed(url = "http://github.com/TheBoostedNeri/Cadence/releases/download/v0.6.0/Cadence.msi")))
        assertNull(WindowsRelease.parse(feed(url = "${WindowsRelease.DOWNLOAD_PREFIX}v0.6.0/Cadence-0.6.0.exe")))
        assertNull(WindowsRelease.parse(feed(sha = "not a hash")))
        assertNull(WindowsRelease.parse(feed(size = 0)))
        assertNull(WindowsRelease.parse(feed(version = "latest")))
        assertNull(WindowsRelease.parse("not json"))
    }

    @Test
    fun comparesVersionsAsNumbers() {
        val release = WindowsRelease.parse(feed(version = "0.10.0", url = "${WindowsRelease.DOWNLOAD_PREFIX}v0.10.0/Cadence-0.10.0.msi"))!!
        assertTrue(isNewer(release, "0.9.3"))
        assertFalse(isNewer(release, "0.10.0"))
        assertFalse(isNewer(release, "0.10"))
        assertFalse(isNewer(release, "1.0.0"))
        // A build from source isn't offered updates.
        assertFalse(isNewer(release, "dev"))
    }

    @Test
    fun knowsAnInstalledCopy() {
        val local = Files.createTempDirectory("cadence-local").toFile()
        assertTrue(isInstalledCopy(File(local, "Cadence/Cadence.exe"), local))
        assertFalse(isInstalledCopy(File(local, "Downloads/Cadence/Cadence.exe"), local))
        assertFalse(isInstalledCopy(null, local))
        local.deleteRecursively()
    }

    @Test
    fun hashesLikeSha256sum() {
        assertEquals(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            sha256("abc".byteInputStream()),
        )
    }
}
