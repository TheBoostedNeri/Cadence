package com.nerijus.cadence.desktop.auth

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import kotlinx.coroutines.CompletableDeferred
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.URLDecoder

/**
 * Where Google sends the browser back after sign-in, for apps that can't claim a URL scheme:
 * a small server on this PC's loopback address, on a port Windows picks, which takes the one
 * redirect and closes. Google's "Desktop app" OAuth clients accept any loopback port.
 */
class LoopbackRedirect private constructor(private val server: HttpServer) : AutoCloseable {
    private val result = CompletableDeferred<Map<String, String>>()

    /** The redirect URI to give Google, such as `http://127.0.0.1:52817`. */
    val redirectUri: String = "http://127.0.0.1:${server.address.port}"

    init {
        server.createContext("/") { exchange -> exchange.use(::receive) }
        server.start()
    }

    /** The redirect's query parameters, once the browser comes back. */
    suspend fun await(): Map<String, String> = result.await()

    override fun close() {
        server.stop(0)
    }

    private fun receive(exchange: HttpExchange) {
        val parameters = parse(exchange.requestURI.rawQuery)
        // Browsers also ask for /favicon.ico and the like; only the redirect itself counts.
        if (exchange.requestURI.path != "/" || ("code" !in parameters && "error" !in parameters)) {
            exchange.sendResponseHeaders(NOT_FOUND, -1)
            return
        }
        val body = page(if ("code" in parameters) CONNECTED else NOT_CONNECTED).toByteArray()
        exchange.responseHeaders.add("Content-Type", "text/html; charset=utf-8")
        exchange.sendResponseHeaders(OK, body.size.toLong())
        exchange.responseBody.write(body)
        result.complete(parameters)
    }

    companion object {
        private const val OK = 200
        private const val NOT_FOUND = 404
        private const val CONNECTED = "Cadence is connected to your YouTube account. You can close this tab."
        private const val NOT_CONNECTED = "Cadence wasn't connected. You can close this tab and try again in Cadence."

        /** Starts listening on the loopback address only, so nothing else on the network can reach it. */
        fun start(): LoopbackRedirect =
            LoopbackRedirect(HttpServer.create(InetSocketAddress(InetAddress.getLoopbackAddress(), 0), 0))

        internal fun parse(query: String?): Map<String, String> = query.orEmpty()
            .split('&')
            .filter { it.isNotEmpty() }
            .associate { pair ->
                val name = pair.substringBefore('=')
                val value = pair.substringAfter('=', "")
                URLDecoder.decode(name, Charsets.UTF_8) to URLDecoder.decode(value, Charsets.UTF_8)
            }

        private fun page(message: String) = """
            <!DOCTYPE html>
            <html><head><meta charset="utf-8"><title>Cadence</title>
            <style>body { font: 16px system-ui, sans-serif; margin: 15vh auto; max-width: 30em; text-align: center; }</style>
            </head><body><p>$message</p></body></html>
        """.trimIndent()
    }
}
