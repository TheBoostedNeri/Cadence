package com.nerijus.cadence.storage

import java.io.File
import java.util.Properties

/**
 * The desktop app's data folder: `%APPDATA%\Cadence` on Windows, `~/Library/Application Support/Cadence`
 * on macOS, `~/.cadence` elsewhere. Each key-value store is a properties file in its `Settings` folder.
 * What belongs to this PC only, caches and the encrypted account, goes in [localDirectory] instead,
 * outside what Windows roams.
 */
class DesktopStorage(
    private val root: File = defaultRoot(),
    val localDirectory: File = defaultLocalRoot(),
) : Storage {
    private val stores = mutableMapOf<String, KeyValueStore>()

    override fun keyValueStore(name: String): KeyValueStore = synchronized(stores) {
        stores.getOrPut(name) { PropertiesStore(File(root, "Settings/$name.properties")) }
    }

    override val filesDirectory: File get() = File(root, "Files").apply { mkdirs() }

    companion object {
        fun defaultRoot(): File {
            val os = System.getProperty("os.name").orEmpty().lowercase()
            val home = File(System.getProperty("user.home"))
            return when {
                "windows" in os -> File(System.getenv("APPDATA")?.let(::File) ?: File(home, "AppData/Roaming"), "Cadence")
                "mac" in os -> File(home, "Library/Application Support/Cadence")
                else -> File(home, ".cadence")
            }
        }

        /** `%LOCALAPPDATA%\Cadence` on Windows, `~/Library/Application Support/Cadence/Local` on macOS,
         *  `~/.local/share/cadence` elsewhere. */
        fun defaultLocalRoot(): File {
            val os = System.getProperty("os.name").orEmpty().lowercase()
            val home = File(System.getProperty("user.home"))
            return when {
                "windows" in os -> File(System.getenv("LOCALAPPDATA")?.let(::File) ?: File(home, "AppData/Local"), "Cadence")
                "mac" in os -> File(home, "Library/Application Support/Cadence/Local")
                else -> File(home, ".local/share/cadence")
            }
        }
    }
}

/** Values kept as text in a properties file, rewritten whole on each change. */
private class PropertiesStore(private val file: File) : KeyValueStore {
    private val values = Properties().apply {
        if (file.isFile) runCatching { file.inputStream().use(::load) }
    }
    private var isEditing = false

    override fun getString(key: String): String? = synchronized(values) { values.getProperty(key) }

    override fun putString(key: String, value: String) = change { values.setProperty(key, value) }

    override fun getBoolean(key: String, default: Boolean) = getString(key)?.toBooleanStrictOrNull() ?: default

    override fun putBoolean(key: String, value: Boolean) = putString(key, value.toString())

    override fun putFloat(key: String, value: Float) = putString(key, value.toString())

    override fun remove(key: String) = change { values.remove(key) }

    override fun floats(): Map<String, Float> = synchronized(values) {
        values.stringPropertyNames().mapNotNull { key -> values.getProperty(key).toFloatOrNull()?.let { key to it } }.toMap()
    }

    override fun edit(changes: KeyValueStore.() -> Unit) {
        synchronized(values) {
            isEditing = true
            try {
                changes()
            } finally {
                isEditing = false
            }
            save()
        }
    }

    private fun change(write: () -> Unit) = synchronized(values) {
        write()
        if (!isEditing) save()
    }

    private fun save() {
        file.parentFile?.mkdirs()
        // Written beside the file first, so a crash mid-write can't leave it half saved.
        val temporary = File(file.path + ".tmp")
        temporary.outputStream().use { values.store(it, null) }
        if (!temporary.renameTo(file)) {
            file.delete()
            temporary.renameTo(file)
        }
    }
}
