package com.nerijus.cadence.auth

import android.app.Activity
import android.content.ActivityNotFoundException
import android.content.Context
import android.net.Uri
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import androidx.browser.customtabs.CustomTabsIntent
import androidx.core.content.edit
import androidx.core.net.toUri
import com.nerijus.cadence.config.AppConfig
import com.nerijus.cadence.model.AppError
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import kotlinx.coroutines.CompletableDeferred

/**
 * Google sign-in on Android, shown in a Chrome Custom Tab, like the iPhone app's. It uses the
 * iPhone app's OAuth client, so Google sends the result back to that client's reversed ID, which
 * this app claims. Tokens are stored encrypted with a key kept in the Android Keystore.
 */
class GoogleAuthService(context: Context, private val config: AppConfig) : OAuthSession(
    client = config.googleClientId?.let(::OAuthClient),
    vault = KeystoreVault(context),
) {
    private var pendingRedirect: CompletableDeferred<Uri?>? = null

    override val clientIdSetting = "GOOGLE_CLIENT_ID"

    suspend fun signIn(activity: Activity) {
        val redirectUri = config.googleRedirectUri ?: throw AppError.MissingClientId
        val redirect = CompletableDeferred<Uri?>()
        pendingRedirect = redirect
        try {
            authorize(
                redirectUri,
                open = { url ->
                    try {
                        CustomTabsIntent.Builder().build().launchUrl(activity, url.toUri())
                    } catch (_: ActivityNotFoundException) {
                        throw AppError.AuthorizationFailed("No browser is installed to sign in with.")
                    }
                },
                awaitRedirect = {
                    redirect.await()?.let { uri ->
                        uri.queryParameterNames.associateWith { uri.getQueryParameter(it).orEmpty() }
                    }
                },
            )
        } finally {
            pendingRedirect = null
        }
    }

    /** Google sent the browser back to the app. Returns whether this was the sign-in's redirect. */
    fun handleRedirect(uri: Uri): Boolean {
        if (uri.scheme != config.googleRedirectScheme) return false
        pendingRedirect?.complete(uri)
        return true
    }

    /** The app came back on screen. If sign-in is still waiting, the browser was closed. */
    fun handleAppResumed() {
        pendingRedirect?.complete(null)
    }
}

/** Keeps the tokens encrypted with AES-GCM under a key that never leaves the Android Keystore. */
private class KeystoreVault(context: Context) : TokenVault {
    private val preferences = context.getSharedPreferences(STORE_NAME, Context.MODE_PRIVATE)

    override fun load(): String? = runCatching {
        val stored = preferences.getString(TOKENS_KEY, null) ?: return null
        val bytes = Base64.decode(stored, Base64.NO_WRAP)
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(TAG_BITS, bytes, 0, IV_BYTES))
        String(cipher.doFinal(bytes, IV_BYTES, bytes.size - IV_BYTES))
    }.getOrNull()

    override fun save(json: String) {
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.ENCRYPT_MODE, key())
        val encrypted = cipher.iv + cipher.doFinal(json.toByteArray())
        preferences.edit { putString(TOKENS_KEY, Base64.encodeToString(encrypted, Base64.NO_WRAP)) }
    }

    override fun clear() {
        preferences.edit { remove(TOKENS_KEY) }
    }

    private fun key(): SecretKey {
        val keyStore = KeyStore.getInstance(KEYSTORE).apply { load(null) }
        (keyStore.getKey(KEY_ALIAS, null) as? SecretKey)?.let { return it }
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, KEYSTORE)
        generator.init(
            KeyGenParameterSpec.Builder(KEY_ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .build(),
        )
        return generator.generateKey()
    }

    private companion object {
        const val STORE_NAME = "google_auth"
        const val TOKENS_KEY = "google.oauth.tokens"
        const val KEYSTORE = "AndroidKeyStore"
        const val KEY_ALIAS = "cadence.google.oauth"
        const val TRANSFORMATION = "AES/GCM/NoPadding"
        const val IV_BYTES = 12
        const val TAG_BITS = 128
    }
}
