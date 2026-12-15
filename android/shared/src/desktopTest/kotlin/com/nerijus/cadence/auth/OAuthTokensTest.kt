package com.nerijus.cadence.auth

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

/** On desktop, where org.json is real; Android's host tests only have its stubs. */
class OAuthTokensTest {
    @Test
    fun tokensSurviveTheVaultsJson() {
        val restored = OAuthTokens.fromJson(OAuthTokens("access", "refresh", 1_234L).toJson())!!
        assertEquals(listOf("access", "refresh"), listOf(restored.accessToken, restored.refreshToken))
        assertEquals(1_234L, restored.expiresAtMillis)
    }

    @Test
    fun unreadableTokensAreNone() {
        assertNull(OAuthTokens.fromJson("not json"))
        assertNull(OAuthTokens.fromJson("""{"accessToken":"a"}"""))
    }
}
