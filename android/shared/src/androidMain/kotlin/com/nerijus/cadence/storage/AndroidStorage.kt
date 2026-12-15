package com.nerijus.cadence.storage

import android.content.Context
import android.content.SharedPreferences
import java.io.File

/** The app's private SharedPreferences, by name, and its files directory. */
class AndroidStorage(context: Context) : Storage {
    private val appContext = context.applicationContext

    override fun keyValueStore(name: String): KeyValueStore =
        PreferencesStore(appContext.getSharedPreferences(name, Context.MODE_PRIVATE))

    override val filesDirectory: File get() = appContext.filesDir
}

private class PreferencesStore(private val preferences: SharedPreferences) : KeyValueStore {
    /** The editor of an [edit] in progress, so its changes are applied together. */
    private var editor: SharedPreferences.Editor? = null

    override fun getString(key: String): String? = preferences.getString(key, null)

    override fun putString(key: String, value: String) = change { putString(key, value) }

    override fun getBoolean(key: String, default: Boolean) = preferences.getBoolean(key, default)

    override fun putBoolean(key: String, value: Boolean) = change { putBoolean(key, value) }

    override fun putFloat(key: String, value: Float) = change { putFloat(key, value) }

    override fun remove(key: String) = change { remove(key) }

    override fun floats(): Map<String, Float> =
        preferences.all.mapNotNull { (key, value) -> (value as? Float)?.let { key to it } }.toMap()

    override fun edit(changes: KeyValueStore.() -> Unit) {
        val batch = preferences.edit()
        editor = batch
        try {
            changes()
        } finally {
            editor = null
        }
        batch.apply()
    }

    private fun change(write: SharedPreferences.Editor.() -> Unit) {
        editor?.write() ?: preferences.edit().apply(write).apply()
    }
}
