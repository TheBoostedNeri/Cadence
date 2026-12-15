package com.nerijus.cadence.desktop.auth

import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import java.net.HttpURLConnection
import java.net.URI
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class LoopbackRedirectTest {
    private fun get(url: String): Pair<Int, String> {
        val connection = URI(url).toURL().openConnection() as HttpURLConnection
        return try {
            val status = connection.responseCode
            status to (if (status < 400) connection.inputStream.bufferedReader().readText() else "")
        } finally {
            connection.disconnect()
        }
    }

    @Test
    fun receivesTheRedirectsParameters() = runBlocking {
        LoopbackRedirect.start().use { redirect ->
            assertTrue(redirect.redirectUri.startsWith("http://127.0.0.1:"))
            // A browser's other requests don't end the sign-in.
            assertEquals(404, get("${redirect.redirectUri}/favicon.ico").first)
            val (status, page) = get("${redirect.redirectUri}/?state=abc&code=4%2F0Ab-c%3D&scope=x")
            assertEquals(200, status)
            assertTrue("connected" in page)
            val parameters = withTimeout(5_000) { redirect.await() }
            assertEquals("4/0Ab-c=", parameters["code"])
            assertEquals("abc", parameters["state"])
        }
    }

    @Test
    fun receivesAnError() = runBlocking {
        LoopbackRedirect.start().use { redirect ->
            val (status, page) = get("${redirect.redirectUri}/?error=access_denied&state=abc")
            assertEquals(200, status)
            assertTrue("wasn't connected" in page)
            assertEquals("access_denied", withTimeout(5_000) { redirect.await() }["error"])
        }
    }

    @Test
    fun parsesQueries() {
        assertEquals(mapOf("a" to "1 2", "b" to ""), LoopbackRedirect.parse("a=1+2&b="))
        assertEquals(emptyMap(), LoopbackRedirect.parse(null))
    }
}
