package com.nerijus.cadence.features.player

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.VolumeDown
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material3.Icon
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import com.nerijus.cadence.designsystem.Opacity
import com.nerijus.cadence.designsystem.Palette
import com.nerijus.cadence.designsystem.Spacing
import com.nerijus.cadence.platform.DesktopVolume

/** The app's own volume, for YouTube's player and downloaded songs; Windows' own stays as it is. */
@Composable
actual fun VolumeSlider(modifier: Modifier) {
    val dimmed = Palette.onPlayer.copy(alpha = Opacity.secondaryOnMedia)
    Row(modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(Spacing.small)) {
        Icon(Icons.AutoMirrored.Filled.VolumeDown, contentDescription = null, tint = dimmed)
        Slider(
            value = DesktopVolume.level,
            onValueChange = DesktopVolume::set,
            modifier = Modifier.weight(1f),
            colors = SliderDefaults.colors(
                thumbColor = Palette.onPlayer,
                activeTrackColor = Palette.onPlayer,
                inactiveTrackColor = Palette.onPlayer.copy(alpha = Opacity.scrubberTrack),
            ),
        )
        Icon(Icons.AutoMirrored.Filled.VolumeUp, contentDescription = null, tint = dimmed)
    }
}
