package io.github.center2055.onionhop.ui.theme

import android.animation.ValueAnimator
import android.app.UiModeManager
import android.content.Context
import android.os.Build
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.MotionScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.platform.LocalContext
import io.github.center2055.onionhop.settings.ThemeSetting
import io.github.center2055.onionhop.textLocale

private val LocalOnionHopColors = staticCompositionLocalOf { LightColors }

/** What `MaterialTheme` does not have. */
object OnionHopTheme {
    val colors: OnionHopColors
        @Composable @ReadOnlyComposable
        get() = LocalOnionHopColors.current
}

/** Whether this phone can give its wallpaper colours to apps. */
val systemColoursAvailable: Boolean get() = Build.VERSION.SDK_INT >= Build.VERSION_CODES.S

@Composable
fun OnionHopTheme(
    theme: ThemeSetting = ThemeSetting.SYSTEM,
    dynamicColour: Boolean = false,
    content: @Composable () -> Unit,
) {
    val context = LocalContext.current
    val dark = theme.isDark()
    var scheme = if (dark) DarkScheme else LightScheme
    var colors = if (dark) DarkColors else LightColors
    if (dynamicColour && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        scheme = if (dark) dynamicDarkColorScheme(context) else dynamicLightColorScheme(context)
        colors = colors.withSystemColours(scheme, dark)
    } else if (context.wantsHighContrast()) {
        scheme = scheme.withHighContrast()
        colors = colors.copy(bulbRest = scheme.outline, bulbRestOnStrong = scheme.outline)
    }
    CompositionLocalProvider(
        LocalOnionHopColors provides colors,
        LocalReducedMotion provides !ValueAnimator.areAnimatorsEnabled(),
    ) {
        MaterialTheme(
            colorScheme = scheme,
            motionScheme = MotionScheme.standard(),
            typography = typographyFor(textLocale()),
            content = content,
        )
    }
}

@Composable
@ReadOnlyComposable
fun ThemeSetting.isDark(): Boolean = when (this) {
    ThemeSetting.SYSTEM -> isSystemInDarkTheme()
    ThemeSetting.LIGHT -> false
    ThemeSetting.DARK -> true
}

/** Android's own wallpaper colours follow this setting by themselves. */
private fun Context.wantsHighContrast(): Boolean =
    Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE &&
        getSystemService(UiModeManager::class.java).contrast >= HIGH_CONTRAST

private const val HIGH_CONTRAST = 0.5f
