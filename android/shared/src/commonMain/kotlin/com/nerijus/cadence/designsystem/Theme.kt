package com.nerijus.cadence.designsystem

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.material3.LocalContentColor
import androidx.compose.runtime.CompositionLocalProvider

/** The app's main color, chosen in Settings, as on iPhone. Each has a light and a dark shade,
 *  the iPhone app's system colors. `name` is what's stored, the same as the iPhone app's. */
enum class AppAccent(val title: String, val light: Color, val dark: Color) {
    Purple("Purple", Color(0xFF5B3DF5), Color(0xFF7B61FF)),
    Indigo("Indigo", Color(0xFF5856D6), Color(0xFF5E5CE6)),
    Blue("Blue", Color(0xFF007AFF), Color(0xFF0A84FF)),
    Teal("Teal", Color(0xFF30B0C7), Color(0xFF40C8E0)),
    Green("Green", Color(0xFF34C759), Color(0xFF30D158)),
    Orange("Orange", Color(0xFFFF9500), Color(0xFFFF9F0A)),
    Red("Red", Color(0xFFFF3B30), Color(0xFFFF453A)),
    Pink("Pink", Color(0xFFFF2D55), Color(0xFFFF375F)),
    ;

    fun color(darkTheme: Boolean) = if (darkTheme) dark else light
}

/** Semantic colors, matching the iPhone and Mac app's Palette and its brand color. */
object Palette {
    /** Assets.xcassets/AccentColor, light and dark: the default app color. */
    val brandLight = AppAccent.Purple.light
    val brandDark = AppAccent.Purple.dark
    val onBrand = Color.White
    val backgroundTopLight = Color(0xFFF3F0FF)
    val backgroundTopDark = Color(0xFF17132B)
    val playerBackground = Color.Black
    val onPlayer = Color.White
    /** Discover's genre tiles, in the order of the iPhone app's genreTints. */
    val genreTints = listOf(
        Color(0xFFFF2D55), Color(0xFFFF9500), Color(0xFFAF52DE), Color(0xFF007AFF), Color(0xFF30B0C7),
        Color(0xFFFF3B30), Color(0xFF5856D6), Color(0xFF34C759), Color(0xFF00C7BE), Color(0xFF32ADE6),
        Color(0xFFA2845E),
    )
    val success = Color(0xFF34C759)
    val warning = Color(0xFFFF9500)
}

/** Cadence's colors and type, following the system's light or dark appearance and tinted with
 *  the app color chosen in Settings. */
@Composable
fun CadenceTheme(
    accent: AppAccent = AppAccent.Purple,
    darkTheme: Boolean = isSystemInDarkTheme(),
    content: @Composable () -> Unit,
) {
    val colors = if (darkTheme) {
        darkColorScheme(
            primary = accent.dark,
            onPrimary = Palette.onBrand,
            surface = Color.Black,
            background = Color.Black,
        )
    } else {
        lightColorScheme(
            primary = accent.light,
            onPrimary = Palette.onBrand,
            surface = Color.White,
            background = Color.White,
        )
    }
    MaterialTheme(colorScheme = colors, typography = CadenceTypography) {
        // Text outside any Surface, such as onboarding's, reads on the background too.
        CompositionLocalProvider(LocalContentColor provides colors.onBackground, content = content)
    }
}

/** The soft brand-tinted wash at the top of every page, like the iPhone app's backgroundGradient. */
@Composable
fun backgroundGradient(darkTheme: Boolean = isSystemInDarkTheme()): Brush {
    val top = if (darkTheme) Palette.backgroundTopDark else Palette.backgroundTopLight
    return Brush.verticalGradient(0f to top, 0.5f to MaterialTheme.colorScheme.background)
}
