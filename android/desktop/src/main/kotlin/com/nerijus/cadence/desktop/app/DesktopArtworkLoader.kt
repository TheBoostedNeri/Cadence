package com.nerijus.cadence.desktop.app

import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.toComposeImageBitmap
import com.nerijus.cadence.config.NetworkCache
import com.nerijus.cadence.images.ArtworkLoader
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.jetbrains.skia.Image
import java.io.File
import java.net.HttpURLConnection
import java.net.URI
import java.security.MessageDigest

/**
 * Artwork for the desktop app: decoded images in memory, and the downloaded files on disk under
 * [cacheDirectory], so covers survive relaunches as they do on Android.
 */
class DesktopArtworkLoader(private val cacheDirectory: File) : ArtworkLoader {
    /** Downloaded songs' own artwork files, by URL, which are used before the network. */
    var localImage: (String) -> File? = { null }

    private val memory = object : LinkedHashMap<String, ImageBitmap>(MEMORY_ENTRIES, 0.75f, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<String, ImageBitmap>) = size > MEMORY_ENTRIES
    }
    @OptIn(kotlinx.coroutines.ExperimentalCoroutinesApi::class)
    private val downloads = Dispatchers.IO.limitedParallelism(NetworkCache.PARALLEL_DOWNLOADS)

    override fun cached(url: String, sizePx: Int): ImageBitmap? = synchronized(memory) { memory[url] }

    override suspend fun load(url: String, sizePx: Int): ImageBitmap? {
        cached(url, sizePx)?.let { return it }
        val image = withContext(downloads) {
            runCatching { Image.makeFromEncoded(bytes(url)).toComposeImageBitmap() }.getOrNull()
        } ?: return null
        synchronized(memory) { memory[url] = image }
        return image
    }

    private fun bytes(url: String): ByteArray {
        localImage(url)?.takeIf { it.isFile }?.let { return it.readBytes() }
        val cached = File(cacheDirectory, sha1(url))
        if (cached.isFile) return cached.readBytes()
        val connection = URI(url).toURL().openConnection() as HttpURLConnection
        connection.connectTimeout = TIMEOUT_MS
        connection.readTimeout = TIMEOUT_MS
        val bytes = try {
            connection.inputStream.use { it.readBytes() }
        } finally {
            connection.disconnect()
        }
        runCatching {
            cacheDirectory.mkdirs()
            val partial = File(cacheDirectory, cached.name + ".part")
            partial.writeBytes(bytes)
            partial.renameTo(cached)
        }
        return bytes
    }

    private fun sha1(text: String): String =
        MessageDigest.getInstance("SHA-1").digest(text.toByteArray()).joinToString("") { "%02x".format(it) }

    private companion object {
        const val MEMORY_ENTRIES = 300
        const val TIMEOUT_MS = 15_000
    }
}
