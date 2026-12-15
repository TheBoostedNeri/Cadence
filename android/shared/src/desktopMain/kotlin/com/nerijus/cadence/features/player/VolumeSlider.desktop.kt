package com.nerijus.cadence.features.player

import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier

/** Windows has its own volume in the taskbar, so desktop shows none here for now. */
@Composable
actual fun VolumeSlider(modifier: Modifier) = Unit
