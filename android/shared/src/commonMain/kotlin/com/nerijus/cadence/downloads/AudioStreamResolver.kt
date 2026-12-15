package com.nerijus.cadence.downloads

import com.nerijus.cadence.config.DownloadPolicy
import com.nerijus.cadence.config.GoogleEndpoint
import com.nerijus.cadence.config.HttpStatus
import com.nerijus.cadence.config.NetworkPolicy
import com.nerijus.cadence.model.AppError
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.schabi.newpipe.extractor.ServiceList
import org.schabi.newpipe.extractor.exceptions.AgeRestrictedContentException
import org.schabi.newpipe.extractor.exceptions.ContentNotAvailableException
import org.schabi.newpipe.extractor.exceptions.GeographicRestrictionException
import org.schabi.newpipe.extractor.exceptions.PaidContentException
import org.schabi.newpipe.extractor.exceptions.PrivateContentException
import org.schabi.newpipe.extractor.exceptions.ReCaptchaException
import org.schabi.newpipe.extractor.exceptions.SignInConfirmNotBotException
import org.schabi.newpipe.extractor.stream.AudioStream
import org.schabi.newpipe.extractor.stream.DeliveryMethod
import org.schabi.newpipe.extractor.stream.StreamInfo
import com.nerijus.cadence.platform.downloadFormats

/**
 * Finds a YouTube video's audio with NewPipeExtractor, entirely on the device, and fetches it.
 * Unofficial: it stops working whenever YouTube changes its player, until the library is updated.
 */
object AudioStreamResolver {

    /** The best audio-only stream in the first of [downloadFormats] YouTube offers, which the
     *  platform plays natively, or else the best in any format. */
    suspend fun audioStream(videoId: String): String = withContext(Dispatchers.IO) {
        NewPipeDownloader.installIfNeeded()
        val info = try {
            StreamInfo.getInfo(ServiceList.YouTube, "${GoogleEndpoint.WATCH}?v=$videoId")
        } catch (error: Exception) {
            throw downloadError(error)
        }
        val playable = info.audioStreams.filter { it.deliveryMethod == DeliveryMethod.PROGRESSIVE_HTTP && it.isUrl }
        val best = downloadFormats.firstNotNullOfOrNull { format ->
            playable.filter { it.format == format }.maxByOrNull(AudioStream::getAverageBitrate)
        }
            ?: playable.maxByOrNull(AudioStream::getAverageBitrate)
            ?: throw AppError.Download("YouTube didn't offer audio for this song that Cadence can save.")
        best.content
    }

    /**
     * Fetches `url` into `destination` in ranges, calling `progress` with 0 to 1 when the size is
     * known. Returns the number of bytes written.
     */
    suspend fun fetch(url: String, destination: File, progress: (Double) -> Unit): Long = withContext(Dispatchers.IO) {
        destination.delete()
        var written = 0L
        var total: Long? = null
        FileOutputStream(destination).use { output ->
            while (total == null || written < total) {
                ensureActive()
                val end = written + DownloadPolicy.CHUNK_BYTES - 1
                val chunk = fetchRange(url, written, end, output)
                total = chunk.total ?: total
                written += chunk.bytes
                total?.let { if (it > 0) progress(written.toDouble() / it) }
                // Without a total, a short range means the file has ended.
                if (chunk.isWholeFile || chunk.bytes == 0L || (chunk.total == null && chunk.bytes < DownloadPolicy.CHUNK_BYTES)) break
            }
        }
        if (written == 0L) throw AppError.Download("YouTube sent an empty file. Try again later.")
        written
    }

    private class Chunk(val bytes: Long, val total: Long?, val isWholeFile: Boolean)

    private fun fetchRange(url: String, start: Long, end: Long, output: FileOutputStream): Chunk {
        val connection = URL(url).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = NetworkPolicy.CONNECT_TIMEOUT_MILLIS
            connection.readTimeout = NetworkPolicy.READ_TIMEOUT_MILLIS
            connection.useCaches = false
            connection.setRequestProperty("User-Agent", DownloadPolicy.USER_AGENT)
            connection.setRequestProperty("Range", "bytes=$start-$end")
            val code = connection.responseCode
            if (code !in HttpStatus.success) {
                throw AppError.Download("YouTube refused the download (error $code). Try again later.")
            }
            // A server that ignores the range sends the whole file at once.
            val isWholeFile = code != HttpStatus.PARTIAL_CONTENT
            if (isWholeFile && start > 0) throw AppError.Download("YouTube stopped the download partway. Try again.")
            val total = if (isWholeFile) {
                connection.contentLengthLong.takeIf { it > 0 }
            } else {
                // Content-Range: bytes 0-1023/4096
                connection.getHeaderField("Content-Range")?.substringAfterLast('/')?.toLongOrNull()
            }
            val bytes = connection.inputStream.use { it.copyTo(output) }
            return Chunk(bytes, total, isWholeFile)
        } catch (error: IOException) {
            throw AppError.from(error)
        } finally {
            connection.disconnect()
        }
    }

    private fun downloadError(error: Exception): Exception = when (error) {
        is CancellationException, is AppError -> error
        is AgeRestrictedContentException -> AppError.Download("This video is age-restricted, so it can't be downloaded.")
        is PrivateContentException -> AppError.Download("This video is private.")
        is PaidContentException -> AppError.Download("This video needs a paid membership.")
        is GeographicRestrictionException -> AppError.Download("This video isn't available in your country.")
        is ContentNotAvailableException -> AppError.Download("This video isn't available.")
        is SignInConfirmNotBotException, is ReCaptchaException -> AppError.Download("YouTube is limiting requests from this device. Try again later.")
        is IOException -> AppError.from(error)
        else -> AppError.Download(
            "Cadence couldn't read this video's audio. YouTube may have changed, and the app needs an update.",
        )
    }
}
