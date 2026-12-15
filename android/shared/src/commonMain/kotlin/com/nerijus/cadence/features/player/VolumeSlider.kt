package com.nerijus.cadence.features.player

import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier

/** The device's media volume, under Now Playing's controls. */
@Composable
expect fun VolumeSlider(modifier: Modifier = Modifier)
