package com.nerijus.cadence.app

import androidx.compose.runtime.staticCompositionLocalOf
import kotlinx.coroutines.CoroutineScope

/** The app's own scope, for work that should outlive the screen that started it. */
val LocalAppScope = staticCompositionLocalOf<CoroutineScope> { error("No app scope provided") }
