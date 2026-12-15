package com.nerijus.cadence.network

import com.nerijus.cadence.config.HttpStatus
import com.nerijus.cadence.config.NetworkPolicy
import com.nerijus.cadence.model.AppError
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

class HttpResponse(val statusCode: Int, val body: String) {
    val isSuccess: Boolean get() = statusCode in HttpStatus.success
}

/** One request off the main thread. Network failures become `AppError`s; HTTP errors come back
 *  as responses for the caller to read. */
suspend fun httpRequest(
    url: String,
    method: String = "GET",
    headers: Map<String, String> = emptyMap(),
    body: String? = null,
    contentType: String? = null,
    useCache: Boolean = false,
): HttpResponse = withContext(Dispatchers.IO) {
    val connection = URL(url).openConnection() as HttpURLConnection
    try {
        connection.connectTimeout = NetworkPolicy.CONNECT_TIMEOUT_MILLIS
        connection.readTimeout = NetworkPolicy.READ_TIMEOUT_MILLIS
        connection.requestMethod = method
        connection.useCaches = useCache
        headers.forEach(connection::setRequestProperty)
        if (body != null) {
            val bytes = body.toByteArray()
            connection.doOutput = true
            contentType?.let { connection.setRequestProperty("Content-Type", it) }
            connection.setFixedLengthStreamingMode(bytes.size)
            connection.outputStream.use { it.write(bytes) }
        } else if (method == "POST") {
            // Google rejects a POST that doesn't state a length, even an empty one.
            connection.doOutput = true
            connection.setFixedLengthStreamingMode(0)
            connection.outputStream.close()
        }
        val statusCode = connection.responseCode
        val stream = if (statusCode in HttpStatus.success) connection.inputStream else connection.errorStream
        HttpResponse(statusCode, stream?.bufferedReader()?.use { it.readText() }.orEmpty())
    } catch (error: Throwable) {
        throw AppError.from(error)
    } finally {
        connection.disconnect()
    }
}

/** `a=1&b=2`, sorted and percent-encoded. */
fun formEncode(parameters: Map<String, String>): String = parameters.entries
    .sortedBy { it.key }
    .joinToString("&") { (name, value) -> "${encode(name)}=${encode(value)}" }

private fun encode(text: String): String = URLEncoder.encode(text, Charsets.UTF_8.name())

/** [base] with [parameters] appended as its query, each encoded as Android's `Uri.encode` does. */
fun urlWithQuery(base: String, vararg parameters: Pair<String, String>): String {
    if (parameters.isEmpty()) return base
    val query = parameters.joinToString("&") { (name, value) -> "${uriEncode(name)}=${uriEncode(value)}" }
    return base + (if ('?' in base) "&" else "?") + query
}

/** Percent-encodes everything but letters, digits and `_-!.~'()*`, in UTF-8, like `Uri.encode`. */
fun uriEncode(text: String): String = buildString {
    text.toByteArray(Charsets.UTF_8).forEach { byte ->
        val char = (byte.toInt() and 0xFF).toChar()
        if (char in 'a'..'z' || char in 'A'..'Z' || char in '0'..'9' || char in "_-!.~'()*") {
            append(char)
        } else {
            append('%').append("%02X".format(byte.toInt() and 0xFF))
        }
    }
}

const val FORM_CONTENT_TYPE = "application/x-www-form-urlencoded"
const val JSON_CONTENT_TYPE = "application/json"
