package com.nerijus.cadence.desktop.auth

import com.nerijus.cadence.auth.TokenVault
import java.io.File
import java.nio.file.Files
import java.nio.file.attribute.PosixFilePermissions

/**
 * Keeps the tokens in [file]: encrypted with the Windows user's key on Windows. Elsewhere,
 * until the Mac's Keychain is used, as text only its owner can read.
 */
class FileTokenVault(private val file: File) : TokenVault {
    override fun load(): String? {
        if (!file.isFile) return null
        val bytes = file.readBytes()
        return if (WindowsDataProtection.isAvailable) {
            String(WindowsDataProtection.unprotect(bytes))
        } else {
            String(bytes)
        }
    }

    override fun save(json: String) {
        val bytes = if (WindowsDataProtection.isAvailable) {
            WindowsDataProtection.protect(json.toByteArray())
        } else {
            json.toByteArray()
        }
        file.parentFile.mkdirs()
        val partial = File(file.parentFile, file.name + ".part")
        partial.writeBytes(bytes)
        if (!WindowsDataProtection.isAvailable) {
            runCatching { Files.setPosixFilePermissions(partial.toPath(), PosixFilePermissions.fromString("rw-------")) }
        }
        if (!partial.renameTo(file)) {
            file.delete()
            partial.renameTo(file)
        }
    }

    override fun clear() {
        file.delete()
    }
}
