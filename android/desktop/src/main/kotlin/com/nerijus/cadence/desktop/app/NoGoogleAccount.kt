package com.nerijus.cadence.desktop.app

import com.nerijus.cadence.auth.GoogleAccount

/**
 * No Google sign-in on desktop yet. The iPhone app's OAuth client only redirects to its reversed
 * client ID, which a Windows app can't claim; desktop needs a "Desktop app" OAuth client and a
 * loopback redirect. Until then the Connect button shows as unavailable.
 */
object NoGoogleAccount : GoogleAccount {
    override val isConfigured = false
    override val isSignedIn = false
    override suspend fun validAccessToken(): String? = null
    override suspend fun refreshAccessToken() = Unit
    override suspend fun signOut() = Unit
}
