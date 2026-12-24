package io.github.center2055.onionhop.ui.theme

import androidx.annotation.FontRes
import androidx.compose.material3.Typography
import androidx.compose.ui.text.ExperimentalTextApi
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontVariation
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.sp
import io.github.center2055.onionhop.R
import java.util.Locale

private val WEIGHTS = listOf(FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold)

/**
 * Arabic, Persian, Azerbaijani in Arabic script and Central Kurdish. Onest has no Arabic letters, and with Android's
 * own ones the lines are higher from Android 15 on.
 */
private val LANGUAGES_WITH_VAZIRMATN = setOf("ar", "fa", "azb", "ckb")

private val onest = variableFont(R.font.onest)
private val vazirmatn = variableFont(R.font.vazirmatn)

/** Letters that a font does not have, such as Chinese ones, come from Android's own fonts. */
private val onestTypography = typography(onest, extraLineHeight = 0)

/** Arabic script needs more room above and below the line. */
private val vazirmatnTypography = typography(vazirmatn, extraLineHeight = 2)

internal fun typographyFor(locale: Locale): Typography =
    if (locale.language in LANGUAGES_WITH_VAZIRMATN) vazirmatnTypography else onestTypography

/** All digits get the same width, so that changing numbers do not make the text jump. */
val TextStyle.withEvenDigits: TextStyle get() = copy(fontFeatureSettings = "tnum")

private fun typography(family: FontFamily, extraLineHeight: Int): Typography {
    fun style(size: TextUnit, lineHeight: Int, weight: FontWeight) = TextStyle(
        fontFamily = family,
        fontWeight = weight,
        fontSize = size,
        lineHeight = (lineHeight + extraLineHeight).sp,
        letterSpacing = 0.sp,
    )
    return Typography(
        fontFamily = family,
        headlineLarge = style(30.sp, 38, FontWeight.SemiBold),
        headlineSmall = style(24.sp, 32, FontWeight.SemiBold),
        titleLarge = style(20.sp, 28, FontWeight.SemiBold),
        titleMedium = style(17.sp, 24, FontWeight.SemiBold),
        bodyLarge = style(16.sp, 24, FontWeight.Medium),
        bodyMedium = style(15.sp, 22, FontWeight.Normal),
        labelLarge = style(13.sp, 18, FontWeight.Medium),
        labelMedium = style(12.sp, 16, FontWeight.Medium),
    )
}

@OptIn(ExperimentalTextApi::class)
private fun variableFont(@FontRes file: Int) = FontFamily(
    WEIGHTS.map { Font(file, it, variationSettings = FontVariation.Settings(FontVariation.weight(it.weight))) },
)
