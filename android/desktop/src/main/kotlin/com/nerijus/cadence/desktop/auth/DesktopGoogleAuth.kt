package com.nerijus.cadence.desktop.auth

import com.nerijus.cadence.auth.OAuthClient
import com.nerijus.cadence.auth.OAuthSession
import com.nerijus.cadence.auth.TokenVault
import com.nerijus.cadence.model.AppError
import kotlinx.coroutines.withTimeoutOrNull
import java.awt.Desktop
import java.net.URI
import kotlin.time.Duration.Companion.minutes

/**
 * Google sign-in on desktop, in the user's own browser. Windows can't claim the iPhone client's
 * reversed-ID scheme, so this uses a "Desktop app" OAuth client (DESKTOP_GOOGLE_CLIENT_ID and its
 * secret) and a [LoopbackRedirect]. Tokens are kept in a [TokenVault].
 */
class DesktopGoogleAuth(client: OAuthClient?, vault: TokenVault) : OAuthSession(client, vault) {
    override val clientIdSetting = "DESKTOP_GOOGLE_CLIENT_ID"

    suspend fun signIn() {
        signInClient
        LoopbackRedirect.start().use { redirect ->
            authorize(
                redirect.redirectUri,
                open = ::openInBrowser,
                // The browser can't tell the app it was closed, so a sign-in left alone gives up.
                awaitRedirect = { withTimeoutOrNull(SIGN_IN_TIMEOUT) { redirect.await() } },
            )
        }
    }

    private fun openInBrowser(url: String) {
        val desktop = Desktop.getDesktop().takeIf { Desktop.isDesktopSupported() && it.isSupported(Desktop.Action.BROWSE) }
            ?: throw AppError.AuthorizationFailed("Cadence couldn't open a browser to sign in with.")
        desktop.browse(URI(url))
    }

    private companion object {
        val SIGN_IN_TIMEOUT = 5.minutes
    }
}
