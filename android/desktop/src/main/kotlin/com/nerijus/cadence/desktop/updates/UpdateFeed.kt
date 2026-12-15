package com.nerijus.cadence.desktop.updates

import org.json.JSONObject
import java.io.File
import java.io.InputStream
import java.security.MessageDigest

/**
 * The newest Windows release, as `updates/windows.json` on main describes it, which
 * `scripts/release-windows.ps1` writes:
 *
 * ```
 * {"version": "0.6.0", "url": "https://github.com/…/releases/download/v0.6.0/Cadence-0.6.0.msi",
 *  "size": 286000000, "sha256": "…", "notes": "https://github.com/…/releases/tag/v0.6.0"}
 * ```
 */
data class WindowsRelease(
    val version: String,
    val url: String,
    val size: Long,
    val sha256: String,
    val notes: String?,
) {
    companion object {
        const val FEED_URL = "https://raw.githubusercontent.com/TheBoostedNeri/Cadence/main/updates/windows.json"

        /** Installers only come from this repository's releases. */
        const val DOWNLOAD_PREFIX = "https://github.com/TheBoostedNeri/Cadence/releases/download/"
        private const val PAGE_PREFIX = "https://github.com/TheBoostedNeri/Cadence/releases/"

        /** The release [json] describes, or null if it's unreadable or points anywhere else. */
        fun parse(json: String, downloadPrefix: String = DOWNLOAD_PREFIX): WindowsRelease? = runCatching {
            val body = JSONObject(json)
            WindowsRelease(
                version = body.getString("version").trim(),
                url = body.getString("url").trim(),
                size = body.getLong("size"),
                sha256 = body.getString("sha256").trim().lowercase(),
                notes = body.optString("notes").trim().takeIf { it.startsWith(PAGE_PREFIX) },
            )
        }.getOrNull()?.takeIf { release ->
            release.url.startsWith(downloadPrefix) && release.url.endsWith(".msi") &&
                release.size > 0 && release.sha256.matches(Regex("[0-9a-f]{64}")) &&
                Version.parse(release.version) != null
        }
    }
}

/** A version such as `0.5.0`, compared part by part as numbers. */
data class Version(private val parts: List<Int>) : Comparable<Version> {
    override fun compareTo(other: Version): Int {
        for (index in 0 until maxOf(parts.size, other.parts.size)) {
            val difference = parts.getOrElse(index) { 0 }.compareTo(other.parts.getOrElse(index) { 0 })
            if (difference != 0) return difference
        }
        return 0
    }

    companion object {
        fun parse(text: String): Version? = text.trim().removePrefix("v").split('.')
            .map { it.toIntOrNull()?.takeIf { part -> part >= 0 } ?: return null }
            .takeIf { it.isNotEmpty() }
            ?.let(::Version)
    }
}

/** Whether [release] is newer than [current]. */
fun isNewer(release: WindowsRelease, current: String): Boolean {
    val new = Version.parse(release.version) ?: return false
    val installed = Version.parse(current) ?: return false
    return new > installed
}

/**
 * Whether this copy was installed by the MSI, which puts it in `%LOCALAPPDATA%\Cadence`, rather
 * than unzipped somewhere: only an installed copy installs updates, which would otherwise land
 * beside it as a second copy.
 */
fun isInstalledCopy(executable: File?, localAppData: File?): Boolean {
    if (executable == null || localAppData == null) return false
    val installDirectory = File(localAppData, "Cadence").canonicalFile
    return executable.canonicalFile.parentFile == installDirectory
}

/** The SHA-256 of [input], in lowercase hex. */
fun sha256(input: InputStream): String {
    val digest = MessageDigest.getInstance("SHA-256")
    val buffer = ByteArray(1 shl 16)
    while (true) {
        val count = input.read(buffer)
        if (count < 0) break
        digest.update(buffer, 0, count)
    }
    return digest.digest().joinToString("") { "%02x".format(it) }
}
