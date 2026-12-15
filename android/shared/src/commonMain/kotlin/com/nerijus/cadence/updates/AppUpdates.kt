package com.nerijus.cadence.updates

/**
 * Updates the app finds and installs itself, where it does (Windows). The Android app's come
 * from wherever it was installed, so it has none. [state] is Compose state.
 */
interface AppUpdates {
    val currentVersion: String
    val state: UpdateState

    /** Looks for a newer version. */
    fun check()

    /** Downloads [UpdateState.Available]'s version and restarts into it, or, for a copy that
     *  wasn't installed, opens its download page. */
    fun install()
}

sealed interface UpdateState {
    data object Idle : UpdateState
    data object Checking : UpdateState
    data object UpToDate : UpdateState

    /** A newer [version]. [canInstall] is false for a copy run from the zip rather than installed:
     *  installing would put a second copy beside it, so it's downloaded by hand instead. */
    data class Available(val version: String, val canInstall: Boolean) : UpdateState

    /** Downloading, [fraction] of the way, or null before the size is known. */
    data class Downloading(val version: String, val fraction: Float?) : UpdateState

    /** About to close and install. */
    data class Installing(val version: String) : UpdateState

    data class Failed(val message: String) : UpdateState
}
