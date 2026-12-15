package com.nerijus.cadence.auth

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.nerijus.cadence.config.GoogleEndpoint
import com.nerijus.cadence.config.GoogleScope
import com.nerijus.cadence.config.OAuthPolicy
import com.nerijus.cadence.model.AppError
import com.nerijus.cadence.network.FORM_CONTENT_TYPE
import com.nerijus.cadence.network.formEncode
import com.nerijus.cadence.network.httpRequest
import com.nerijus.cadence.network.urlWithQuery
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import org.json.JSONObject
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64

/** Where a platform keeps the signed-in account's tokens, encrypted: [OAuthTokens.toJson] text. */
interface TokenVault {
    fun load(): String?
    fun save(json: String)
    fun clear()
}

/** An OAuth client the app signs in with. Desktop clients come with a secret, which Google
 *  doesn't treat as confidential in installed apps but still asks for. */
data class OAuthClient(val id: String, val secret: String? = null)

/**
 * Google OAuth 2.0 for installed apps: the authorization code flow with PKCE (RFC 7636). This is
 * what every platform shares: the tokens, refreshing them one at a time, and signing out. Each
 * platform shows Google's page in its own way and brings back the redirect.
 */
abstract class OAuthSession(
    /** Null when the build has no client ID, so the app can't sign in. */
    private val client: OAuthClient?,
    private val vault: TokenVault,
) : GoogleAccount {
    private var tokens: OAuthTokens? = runCatching { vault.load()?.let(OAuthTokens::fromJson) }.getOrNull()
    private val refreshLock = Mutex()

    override var isSignedIn by mutableStateOf(tokens != null)
        protected set

    override val isConfigured: Boolean get() = client != null

    /** The client this session signs in with, or [AppError.MissingClientId] without one. */
    protected val signInClient: OAuthClient get() = client ?: throw AppError.MissingClientId

    /**
     * Signs in: Google's consent page goes to [redirectUri], which brings back a code for
     * [awaitRedirect] to return, as the redirect's query parameters, or null if it was closed.
     */
    protected suspend fun authorize(
        redirectUri: String,
        open: (url: String) -> Unit,
        awaitRedirect: suspend () -> Map<String, String>?,
    ) {
        val client = signInClient
        val verifier = Pkce.randomString()
        val state = Pkce.randomString()
        open(
            urlWithQuery(
                GoogleEndpoint.AUTHORIZE,
                "client_id" to client.id,
                "redirect_uri" to redirectUri,
                "response_type" to "code",
                "scope" to GoogleScope.YOUTUBE,
                "code_challenge" to Pkce.challenge(verifier),
                "code_challenge_method" to "S256",
                "state" to state,
            ),
        )
        val callback = awaitRedirect() ?: throw AppError.SignInCancelled
        callback["error"]?.let { error ->
            throw if (error == "access_denied") AppError.SignInCancelled else AppError.AuthorizationFailed(error)
        }
        val code = callback["code"]
        if (callback["state"] != state || code == null) {
            throw AppError.AuthorizationFailed("The sign-in response couldn't be verified.")
        }
        val response = requestToken(
            client,
            mapOf(
                "grant_type" to "authorization_code",
                "code" to code,
                "redirect_uri" to redirectUri,
                "code_verifier" to verifier,
            ),
        )
        val refreshToken = response.optString("refresh_token").ifEmpty { null }
            ?: throw AppError.AuthorizationFailed("Google didn't grant offline access.")
        save(OAuthTokens.from(response, refreshToken))
    }

    override suspend fun signOut() {
        val refreshToken = tokens?.refreshToken
        clearSession()
        refreshToken ?: return
        // Best effort: revoking also removes the app from the user's Google account permissions.
        runCatching {
            httpRequest(
                GoogleEndpoint.REVOKE,
                method = "POST",
                body = formEncode(mapOf("token" to refreshToken)),
                contentType = FORM_CONTENT_TYPE,
            )
        }
    }

    // Tokens

    /** A current access token, refreshing it if needed, or null when no account is connected. */
    override suspend fun validAccessToken(): String? {
        val current = tokens ?: return null
        if (current.expiresAtMillis > System.currentTimeMillis()) return current.accessToken
        return refreshedTokens(current).accessToken
    }

    override suspend fun refreshAccessToken() {
        tokens?.let { refreshedTokens(it) }
    }

    /** One refresh at a time; requests that waited use the token it got. */
    private suspend fun refreshedTokens(stale: OAuthTokens): OAuthTokens = refreshLock.withLock {
        val current = tokens ?: throw AppError.SignInRequired
        if (current !== stale && current.expiresAtMillis > System.currentTimeMillis()) return current
        val client = client ?: throw AppError.SignInRequired
        try {
            val response = requestToken(
                client,
                mapOf("grant_type" to "refresh_token", "refresh_token" to current.refreshToken),
            )
            val refreshToken = response.optString("refresh_token").ifEmpty { current.refreshToken }
            OAuthTokens.from(response, refreshToken).also(::save)
        } catch (error: AppError.SessionExpired) {
            clearSession()
            throw error
        }
    }

    private suspend fun requestToken(client: OAuthClient, parameters: Map<String, String>): JSONObject {
        val withClient = parameters + ("client_id" to client.id) +
            (client.secret?.let { mapOf("client_secret" to it) } ?: emptyMap())
        val response = httpRequest(
            GoogleEndpoint.TOKEN,
            method = "POST",
            body = formEncode(withClient),
            contentType = FORM_CONTENT_TYPE,
        )
        val json = runCatching { JSONObject(response.body) }.getOrNull()
        if (!response.isSuccess) {
            if (json?.optString("error") == "invalid_grant") throw AppError.SessionExpired
            throw AppError.AuthorizationFailed(
                json?.optString("error_description")?.ifEmpty { null }
                    ?: json?.optString("error")?.ifEmpty { null }
                    ?: "Google returned status ${response.statusCode}.",
            )
        }
        return json ?: throw AppError.Decoding
    }

    private fun save(newTokens: OAuthTokens) {
        tokens = newTokens
        isSignedIn = true
        // If storing fails the session still works until the app quits.
        runCatching { vault.save(newTokens.toJson()) }
    }

    private fun clearSession() {
        tokens = null
        isSignedIn = false
        runCatching { vault.clear() }
    }
}

/** The signed-in account's tokens, as the vault keeps them. */
internal class OAuthTokens(val accessToken: String, val refreshToken: String, val expiresAtMillis: Long) {
    fun toJson(): String = JSONObject()
        .put("accessToken", accessToken)
        .put("refreshToken", refreshToken)
        .put("expiresAtMillis", expiresAtMillis)
        .toString()

    companion object {
        private const val MILLIS_PER_SECOND = 1_000L

        fun from(response: JSONObject, refreshToken: String) = OAuthTokens(
            accessToken = response.getString("access_token"),
            refreshToken = refreshToken,
            expiresAtMillis = System.currentTimeMillis() +
                response.optLong("expires_in") * MILLIS_PER_SECOND - OAuthPolicy.EXPIRY_LEEWAY_MILLIS,
        )

        fun fromJson(json: String): OAuthTokens? = runCatching {
            val stored = JSONObject(json)
            OAuthTokens(stored.getString("accessToken"), stored.getString("refreshToken"), stored.getLong("expiresAtMillis"))
        }.getOrNull()
    }
}

/** Proof Key for Code Exchange (RFC 7636). */
internal object Pkce {
    private const val RANDOM_BYTES = 32
    private val urlSafe = Base64.getUrlEncoder().withoutPadding()

    fun randomString(): String = urlSafe.encodeToString(ByteArray(RANDOM_BYTES).also(SecureRandom()::nextBytes))

    fun challenge(verifier: String): String =
        urlSafe.encodeToString(MessageDigest.getInstance("SHA-256").digest(verifier.toByteArray()))
}
