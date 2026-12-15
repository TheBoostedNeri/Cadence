package com.nerijus.cadence.downloads

import com.nerijus.cadence.config.DownloadPolicy
import com.nerijus.cadence.config.NetworkPolicy
import java.net.HttpURLConnection
import java.net.URL
import org.schabi.newpipe.extractor.NewPipe
import org.schabi.newpipe.extractor.downloader.Downloader
import org.schabi.newpipe.extractor.downloader.Request
import org.schabi.newpipe.extractor.downloader.Response
import org.schabi.newpipe.extractor.exceptions.ReCaptchaException

/**
 * NewPipeExtractor's network access, over `HttpURLConnection` like the rest of the app, so no
 * HTTP library is added. NewPipe calls it from the thread it runs on, which is always a
 * background one here.
 */
class NewPipeDownloader private constructor() : Downloader() {

    override fun execute(request: Request): Response {
        val connection = URL(request.url()).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = NetworkPolicy.CONNECT_TIMEOUT_MILLIS
            connection.readTimeout = NetworkPolicy.READ_TIMEOUT_MILLIS
            connection.requestMethod = request.httpMethod()
            connection.useCaches = false
            connection.setRequestProperty("User-Agent", DownloadPolicy.USER_AGENT)
            request.headers().forEach { (name, values) ->
                connection.setRequestProperty(name, values.joinToString(", "))
            }
            request.dataToSend()?.let { body ->
                connection.doOutput = true
                connection.setFixedLengthStreamingMode(body.size)
                connection.outputStream.use { it.write(body) }
            }
            val code = connection.responseCode
            if (code == TOO_MANY_REQUESTS) {
                throw ReCaptchaException("YouTube asked to confirm this isn't a robot.", request.url())
            }
            val stream = if (code < ERROR_CODES) connection.inputStream else connection.errorStream
            val body = stream?.bufferedReader()?.use { it.readText() }.orEmpty()
            val headers = connection.headerFields.filterKeys { it != null }
            return Response(code, connection.responseMessage, headers, body, connection.url.toString())
        } finally {
            connection.disconnect()
        }
    }

    companion object {
        private const val TOO_MANY_REQUESTS = 429
        private const val ERROR_CODES = 400
        private var isInstalled = false

        /** Registers this downloader with NewPipe the first time it's needed. */
        @Synchronized
        fun installIfNeeded() {
            if (isInstalled) return
            NewPipe.init(NewPipeDownloader())
            isInstalled = true
        }
    }
}
