package io.github.center2055.onionhop.ui.theme

import androidx.compose.material3.ColorScheme
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import org.junit.Assert.assertTrue
import org.junit.Test

/** The limits of WCAG 2: 4.5 for text, 3 for shapes that mean something. */
class ContrastTest {
    @Test
    fun light() = check(LightScheme, LightColors)

    @Test
    fun dark() = check(DarkScheme, DarkColors)

    private fun check(scheme: ColorScheme, colors: OnionHopColors) {
        for ((name, background) in listOf("screen" to scheme.background, "card" to colors.card)) {
            val texts = with(scheme) { listOf(onSurface, onSurfaceVariant, primary, error, colors.sprout, colors.hold) }
            texts.forEachIndexed { index, text -> assertContrast("text $index on $name", TEXT, text, background) }
            val shapes = listOf(colors.brand, colors.bulbActive, scheme.outline)
            shapes.forEachIndexed { index, shape -> assertContrast("shape $index on $name", SHAPE, shape, background) }
        }
        // What the onion can show on a strong button.
        assertContrast("failed on strong", SHAPE, scheme.error, scheme.primaryContainer)
        assertContrast("line on strong", SHAPE, scheme.primary, scheme.primaryContainer)
        val pairs = with(scheme) {
            listOf(
                onPrimary to primary,
                onPrimaryContainer to primaryContainer,
                onSecondaryContainer to secondaryContainer,
                onSurfaceVariant to secondaryContainer,
                onSurface to surfaceContainerHighest,
                onErrorContainer to errorContainer,
                inverseOnSurface to inverseSurface,
                colors.onBrand to colors.brand,
                colors.onSproutContainer to colors.sproutContainer,
                colors.onHoldContainer to colors.holdContainer,
            )
        }
        pairs.forEachIndexed { index, (text, container) -> assertContrast("pair $index", TEXT, text, container) }
    }

    private fun assertContrast(name: String, limit: Float, one: Color, other: Color) {
        val (dark, light) = listOf(one.luminance(), other.luminance()).sorted()
        val contrast = (light + 0.05f) / (dark + 0.05f)
        assertTrue("$name: $contrast", contrast >= limit)
    }

    private companion object {
        const val TEXT = 4.5f
        const val SHAPE = 3f
    }
}
