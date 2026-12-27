package io.github.center2055.onionhop.ui.home

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.IntrinsicMeasurable
import androidx.compose.ui.layout.IntrinsicMeasureScope
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.layout.Measurable
import androidx.compose.ui.layout.MeasurePolicy
import androidx.compose.ui.layout.MeasureResult
import androidx.compose.ui.layout.MeasureScope
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.coerceAtLeast
import androidx.compose.ui.unit.coerceAtMost
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.ui.theme.LocalReducedMotion
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import kotlin.math.sqrt

private const val PRESSED_SCALE = 0.97f
private const val DISABLED_ALPHA = 0.38f

private val DIAMETER_MIN = 96.dp
private val ONION_MIN = 56.dp

/** Between the word and the edge of the circle. */
private val EDGE = 6.dp

// Parts of the diameter.
private const val ONION_TOP = 0.06f
private const val ONION_MAX = 0.66f

/** The lowest end of the word, below the middle. A wide word has to end higher up, where the circle is wider. */
private const val WORD_END = 0.36f

/** A line that needs more than this breaks between two words. Only a single long word gets [WORD_WIDTH_MAX]. */
private const val WORD_WIDTH = 0.86f
private const val WORD_WIDTH_MAX = 0.9f

/** What a word of [WORD_WIDTH] leaves for itself and the onion from top to bottom. */
private const val USABLE_HEIGHT = 0.59f

/**
 * The button of Home: a circle with the onion, and below it the word for what a tap does. A strong button is indigo,
 * the others have the calm colour of a card. The circle is as high as the least height it is given, or larger if the
 * word needs that.
 */
@Composable
internal fun OnionButton(button: HomeButton, look: BulbLook, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val scheme = MaterialTheme.colorScheme
    val colors = OnionHopTheme.colors
    val interactions = remember { MutableInteractionSource() }
    val isPressed by interactions.collectIsPressedAsState()
    val isFocused by interactions.collectIsFocusedAsState()
    val isEnabled = button != HomeButton.DISCONNECTING

    val surface = animateColorAsState(if (button.strong) scheme.primaryContainer else colors.card, label = "circle")
    val rest = animateColorAsState(if (button.strong) colors.bulbRestOnStrong else colors.bulbRest, label = "rest")
    val scale = animateFloatAsState(if (isPressed && !LocalReducedMotion.current) PRESSED_SCALE else 1f, label = "press")
    val edge = when {
        isFocused -> BorderStroke(4.dp, scheme.onBackground)
        button.strong -> BorderStroke(3.dp, colors.brand)
        else -> BorderStroke(2.dp, scheme.outlineVariant)
    }
    Layout(
        content = {
            Text(
                stringResource(button.label),
                color = when {
                    !isEnabled -> scheme.onSurface.copy(alpha = DISABLED_ALPHA)
                    button.strong -> scheme.onPrimaryContainer
                    else -> scheme.onSurface
                },
                textAlign = TextAlign.Center,
                style = MaterialTheme.typography.titleMedium,
            )
            AnimatedBulb(look, surface = { surface.value }, rest = { rest.value })
        },
        modifier = modifier
            .graphicsLayer {
                scaleX = scale.value
                scaleY = scale.value
            }
            .clip(CircleShape)
            .drawBehind { drawRect(surface.value) }
            .border(edge, CircleShape)
            .clickable(
                interactions,
                ripple(),
                enabled = isEnabled,
                onClickLabel = stringResource(button.clickLabel),
                role = Role.Button,
                onClick = onClick,
            ),
        measurePolicy = OnionButtonPolicy,
    )
}

/** The buttons that people see most of the time. */
internal val UsualButtons = listOf(HomeButton.CONNECT, HomeButton.CANCEL, HomeButton.DISCONNECT)

/** Has the least size of an [OnionButton] with the word of this [button], but is not for showing. */
@Composable
internal fun OnionButtonRoom(button: HomeButton) = Layout(
    content = { Text(stringResource(button.label), style = MaterialTheme.typography.titleMedium) },
    Modifier.clearAndSetSemantics {},
    measurePolicy = OnionButtonPolicy,
)

/** Where the onion and the word are in the circle, from its top. */
internal data class CircleFit(val onionTop: Dp, val onion: Dp, val wordTop: Dp)

/** The corners of the [word] stay inside a circle of this [diameter], and the onion gets the space above it. */
internal fun fitCircle(diameter: Dp, word: DpSize): CircleFit {
    val radius = diameter / 2
    val reach = (radius - EDGE).value
    val half = word.width.value / 2
    val lowest = sqrt((reach * reach - half * half).coerceAtLeast(0f)).dp
    val wordTop = radius + lowest.coerceAtMost(diameter * WORD_END) - word.height
    val top = diameter * ONION_TOP
    val space = (wordTop - Spacing.xs - top).coerceAtLeast(0.dp)
    val onion = space.coerceAtMost(diameter * ONION_MAX)
    return CircleFit(top + (space - onion) / 2, onion, wordTop)
}

private object OnionButtonPolicy : MeasurePolicy {
    override fun MeasureScope.measure(measurables: List<Measurable>, constraints: Constraints): MeasureResult {
        val (word, onion) = measurables
        val diameter = maxOf(constraints.minHeight, smallestCircle(word)).coerceAtMost(constraints.maxWidth)
        val placedWord = word.measure(Constraints(maxWidth = wordWidth(word, diameter)))
        val fit = fitCircle(diameter.toDp(), DpSize(placedWord.width.toDp(), placedWord.height.toDp()))
        val onionHeight = fit.onion.roundToPx()
        val placedOnion = onion.measure(Constraints(minHeight = onionHeight, maxHeight = onionHeight))
        return layout(diameter, diameter) {
            placedOnion.place((diameter - placedOnion.width) / 2, fit.onionTop.roundToPx())
            placedWord.place((diameter - placedWord.width) / 2, fit.wordTop.roundToPx())
        }
    }

    /** The smallest circle that has room for the word. */
    override fun IntrinsicMeasureScope.minIntrinsicHeight(measurables: List<IntrinsicMeasurable>, width: Int): Int =
        smallestCircle(measurables.first()).coerceAtMost(width)

    /** With the text in one line or in several, whatever takes less. */
    private fun Density.smallestCircle(text: IntrinsicMeasurable): Int =
        minOf(smallestCircle(text, text.maxIntrinsicWidth(Constraints.Infinity)), smallestCircle(text, longestWord(text)))

    private fun Density.smallestCircle(text: IntrinsicMeasurable, width: Int): Int {
        val height = text.minIntrinsicHeight(width) + (Spacing.xs + ONION_MIN).roundToPx()
        return maxOf(DIAMETER_MIN.roundToPx(), (width / WORD_WIDTH).toInt() + 1, (height / USABLE_HEIGHT).toInt() + 1)
    }

    private fun wordWidth(word: IntrinsicMeasurable, diameter: Int): Int =
        maxOf((diameter * WORD_WIDTH).toInt(), minOf(longestWord(word), (diameter * WORD_WIDTH_MAX).toInt()))

    private fun longestWord(text: IntrinsicMeasurable): Int = text.minIntrinsicWidth(Constraints.Infinity)
}
