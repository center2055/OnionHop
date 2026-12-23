package io.github.center2055.onionhop.ui.theme

import androidx.compose.material3.ColorScheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Immutable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp

/**
 * The colours that Material has no place for. Indigo means "act here" and is the onion itself. Green, amber and red
 * only tell the state of the connection: sprout is connected, hold is waiting, and Material's error is failed.
 */
@Immutable
data class OnionHopColors(
    /** The main button. */
    val brand: Color,
    val onBrand: Color,
    val bulbActive: Color,
    val bulbRest: Color,
    /** The same on Material's `primaryContainer`, the colour of a strong onion button. */
    val bulbRestOnStrong: Color,
    /** Rows and boxes that lie on the background. */
    val card: Color,
    val sprout: Color,
    val onSprout: Color,
    val sproutContainer: Color,
    val onSproutContainer: Color,
    val hold: Color,
    val onHold: Color,
    val holdContainer: Color,
    val onHoldContainer: Color,
)

internal val LightColors = OnionHopColors(
    brand = Color(0xFF5031A8),
    onBrand = Color(0xFFFFFFFF),
    bulbActive = Color(0xFF5031A8),
    bulbRest = Color(0xFFCFD1DB),
    bulbRestOnStrong = Color(0xFFAEA3D1),
    card = Color(0xFFFFFFFF),
    sprout = Color(0xFF1A7547),
    onSprout = Color(0xFFFFFFFF),
    sproutContainer = Color(0xFFD2F0DD),
    onSproutContainer = Color(0xFF0A3B22),
    hold = Color(0xFF855600),
    onHold = Color(0xFFFFFFFF),
    holdContainer = Color(0xFFFFE7BF),
    onHoldContainer = Color(0xFF3E2800),
)

internal val DarkColors = OnionHopColors(
    brand = Color(0xFF7353D9),
    onBrand = Color(0xFFFFFFFF),
    bulbActive = Color(0xFF9179EA),
    bulbRest = Color(0xFF3A3C45),
    bulbRestOnStrong = Color(0xFF705EAA),
    card = Color(0xFF1C1D21),
    sprout = Color(0xFF6FD59B),
    onSprout = Color(0xFF00391F),
    sproutContainer = Color(0xFF16402B),
    onSproutContainer = Color(0xFFB9F0CD),
    hold = Color(0xFFF0BE62),
    onHold = Color(0xFF422C00),
    holdContainer = Color(0xFF4A3400),
    onHoldContainer = Color(0xFFFFE3B0),
)

private val LightScreen = Color(0xFFF4F4F7)
private val DarkScreen = Color(0xFF111214)

internal val LightScheme = lightColorScheme(
    primary = Color(0xFF5031A8),
    onPrimary = Color(0xFFFFFFFF),
    primaryContainer = Color(0xFFE6E0FA),
    onPrimaryContainer = Color(0xFF2C1470),
    inversePrimary = Color(0xFFB9A8F8),
    secondary = Color(0xFF585C6B),
    onSecondary = Color(0xFFFFFFFF),
    secondaryContainer = Color(0xFFE2E3EC),
    onSecondaryContainer = Color(0xFF21242F),
    tertiary = LightColors.sprout,
    onTertiary = LightColors.onSprout,
    tertiaryContainer = LightColors.sproutContainer,
    onTertiaryContainer = LightColors.onSproutContainer,
    background = LightScreen,
    onBackground = Color(0xFF17181C),
    surface = LightScreen,
    onSurface = Color(0xFF17181C),
    surfaceVariant = Color(0xFFDCDCE5),
    onSurfaceVariant = Color(0xFF53565F),
    inverseSurface = Color(0xFF2E3036),
    inverseOnSurface = Color(0xFFF2F2F5),
    error = Color(0xFFB3261E),
    onError = Color(0xFFFFFFFF),
    errorContainer = Color(0xFFFBDDD9),
    onErrorContainer = Color(0xFF5C120D),
    outline = Color(0xFF757985),
    outlineVariant = Color(0xFFC9CBD4),
    surfaceBright = LightColors.card,
    surfaceDim = Color(0xFFDCDCE5),
    surfaceContainerLowest = LightColors.card,
    surfaceContainerLow = Color(0xFFEFEFF3),
    surfaceContainer = Color(0xFFE9E9EF),
    surfaceContainerHigh = Color(0xFFE3E3EA),
    surfaceContainerHighest = Color(0xFFDCDCE5),
)

internal val DarkScheme = darkColorScheme(
    primary = Color(0xFFB9A8F8),
    onPrimary = Color(0xFF25105F),
    primaryContainer = Color(0xFF3D2688),
    onPrimaryContainer = Color(0xFFE6E0FA),
    inversePrimary = Color(0xFF5031A8),
    secondary = Color(0xFFC0C4D2),
    onSecondary = Color(0xFF2A2D38),
    secondaryContainer = Color(0xFF363944),
    onSecondaryContainer = Color(0xFFE0E2EC),
    tertiary = DarkColors.sprout,
    onTertiary = DarkColors.onSprout,
    tertiaryContainer = DarkColors.sproutContainer,
    onTertiaryContainer = DarkColors.onSproutContainer,
    background = DarkScreen,
    onBackground = Color(0xFFECEDF0),
    surface = DarkScreen,
    onSurface = Color(0xFFECEDF0),
    surfaceVariant = Color(0xFF313339),
    onSurfaceVariant = Color(0xFFB4B7C0),
    inverseSurface = Color(0xFFE5E6EA),
    inverseOnSurface = Color(0xFF2E3036),
    error = Color(0xFFFFB4A9),
    onError = Color(0xFF690005),
    errorContainer = Color(0xFF5E1A14),
    onErrorContainer = Color(0xFFFFDAD4),
    outline = Color(0xFF8D909B),
    outlineVariant = Color(0xFF3C3E46),
    surfaceBright = Color(0xFF313339),
    surfaceDim = DarkScreen,
    surfaceContainerLowest = DarkScreen,
    surfaceContainerLow = Color(0xFF17181B),
    surfaceContainer = DarkColors.card,
    surfaceContainerHigh = Color(0xFF26272C),
    surfaceContainerHighest = Color(0xFF313339),
)

private const val REST_STRENGTH = 0.3f

/** Takes the colours of the phone's wallpaper from [scheme]. What tells the state of the connection stays the same. */
internal fun OnionHopColors.withSystemColours(scheme: ColorScheme, dark: Boolean) = copy(
    brand = scheme.primary,
    onBrand = scheme.onPrimary,
    bulbActive = scheme.primary,
    bulbRestOnStrong = lerp(scheme.primaryContainer, scheme.onPrimaryContainer, REST_STRENGTH),
    card = if (dark) scheme.surfaceContainer else scheme.surfaceBright,
)

internal fun ColorScheme.withHighContrast() = copy(onSurfaceVariant = onSurface, outlineVariant = outline)
