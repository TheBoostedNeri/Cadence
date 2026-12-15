package com.nerijus.cadence.storage

import java.io.File

/** Where the app keeps what it saves: small named stores of settings and caches, and files. */
interface Storage {
    /** The store called [name], the same one each time. */
    fun keyValueStore(name: String): KeyValueStore

    /** The app's own folder for files that should last, such as downloads. */
    val filesDirectory: File
}

/** Values saved under string keys, written straight away. */
interface KeyValueStore {
    fun getString(key: String): String?
    fun putString(key: String, value: String)
    fun getBoolean(key: String, default: Boolean): Boolean
    fun putBoolean(key: String, value: Boolean)
    fun putFloat(key: String, value: Float)
    fun remove(key: String)

    /** Every value saved as a float, by key. */
    fun floats(): Map<String, Float>

    /** Puts several values at once, saved together. */
    fun edit(changes: KeyValueStore.() -> Unit) = changes()
}
