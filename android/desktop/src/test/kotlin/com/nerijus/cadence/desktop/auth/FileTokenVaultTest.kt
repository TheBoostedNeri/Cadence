package com.nerijus.cadence.desktop.auth

import java.nio.file.Files
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull

class FileTokenVaultTest {
    private val json = """{"accessToken":"ya29.secret","refreshToken":"1//refresh","expiresAtMillis":1}"""

    @Test
    fun keepsTokensEncryptedOnWindows() {
        val file = Files.createTempDirectory("cadence-vault").resolve("Account/google-oauth.bin").toFile()
        val vault = FileTokenVault(file)
        assertNull(vault.load())

        vault.save(json)
        assertEquals(json, vault.load())
        if (WindowsDataProtection.isAvailable) {
            assertFalse("refresh" in String(file.readBytes(), Charsets.ISO_8859_1), "The file holds the token in the clear")
        }

        // Saving again replaces the file.
        vault.save(json.replace("1//refresh", "1//newer"))
        assertEquals(json.replace("1//refresh", "1//newer"), vault.load())

        vault.clear()
        assertNull(vault.load())
        file.parentFile.parentFile.deleteRecursively()
    }

    @Test
    fun dataProtectionRoundTrips() {
        if (!WindowsDataProtection.isAvailable) return
        val plain = "Cadence ✓".toByteArray()
        val encrypted = WindowsDataProtection.protect(plain)
        assertFalse(encrypted.contentEquals(plain))
        assertContentEquals(plain, WindowsDataProtection.unprotect(encrypted))
        assertContentEquals(ByteArray(0), WindowsDataProtection.unprotect(WindowsDataProtection.protect(ByteArray(0))))
    }
}
