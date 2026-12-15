package com.nerijus.cadence.network

import kotlin.test.Test
import kotlin.test.assertEquals

/** `urlWithQuery` replaced Android's `Uri.Builder.appendQueryParameter`, so it must encode the same way. */
class UrlWithQueryTest {
    @Test
    fun encodesSpacesAsPercentTwenty() {
        assertEquals(
            "https://www.youtube.com/results?search_query=Rick%20Astley%20Never%20Gonna%20Give%20You%20Up",
            urlWithQuery("https://www.youtube.com/results", "search_query" to "Rick Astley Never Gonna Give You Up"),
        )
    }

    @Test
    fun leavesUnreservedCharactersAlone() {
        assertEquals("a-z_0.9~!'()*", uriEncode("a-z_0.9~!'()*"))
    }

    @Test
    fun encodesReservedCharactersAndUnicodeAsUtf8() {
        assertEquals("AC%2FDC%20%26%20Bj%C3%B6rk%3F%3D%2B", uriEncode("AC/DC & Björk?=+"))
    }

    @Test
    fun appendsSeveralParametersInOrder() {
        assertEquals(
            "https://itunes.apple.com/lookup?id=42&entity=song&limit=10&country=US",
            urlWithQuery(
                "https://itunes.apple.com/lookup",
                "id" to "42",
                "entity" to "song",
                "limit" to "10",
                "country" to "US",
            ),
        )
    }

    @Test
    fun joinsAnExistingQueryWithAnAmpersand() {
        assertEquals("https://example.com/a?b=1&c=2", urlWithQuery("https://example.com/a?b=1", "c" to "2"))
    }
}
