package com.nerijus.cadence.auth

/** The signed-in Google account's access token, which each platform's sign-in keeps. */
interface AccessTokenProvider {
    /** A token that hasn't expired, refreshed first if needed, or null when signed out. */
    suspend fun validAccessToken(): String?

    /** Gets a new token, after the API turned the current one down. */
    suspend fun refreshAccessToken()
}

/** The Google account the app is signed in with, as the screens see it. */
interface GoogleAccount : AccessTokenProvider {
    /** Whether the app has an OAuth client to sign in with. */
    val isConfigured: Boolean

    /** The Config/Secrets.xcconfig setting that holds this platform's OAuth client ID. */
    val clientIdSetting: String

    /** Observable: whether an account is connected. */
    val isSignedIn: Boolean

    suspend fun signOut()
}
