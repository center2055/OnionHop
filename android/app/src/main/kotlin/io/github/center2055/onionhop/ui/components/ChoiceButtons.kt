package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.material3.ButtonGroupDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.ToggleButton
import androidx.compose.material3.ToggleButtonDefaults
import androidx.compose.material3.ToggleButtonShapes
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing

private val SidePadding = 12.dp

/**
 * A few choices, of which exactly one is [selected]: buttons side by side, an even number of them also in two lines, or
 * rows below each other if the words of a language or a large font need the space.
 */
@Composable
fun <T> ChoiceButtons(
    choices: List<T>,
    selected: T,
    onSelect: (T) -> Unit,
    enabled: Boolean = true,
    label: @Composable (T) -> String,
) = BoxWithConstraints {
    val labels = choices.map { label(it) }
    val needed = widest(labels) + SidePadding * 2
    val perLine = buttonsPerLine(choices.size) { count ->
        needed <= (maxWidth - ButtonGroupDefaults.ConnectedSpaceBetween * (count - 1)) / count
    }
    val onSelectIndex = { index: Int -> onSelect(choices[index]) }
    if (perLine != null) {
        Buttons(labels, perLine, choices.indexOf(selected), onSelectIndex, enabled)
    } else {
        ChoiceRows(labels, choices.indexOf(selected), onSelectIndex, enabled)
    }
}

/** All [count] of them, or half of them if there are two or more in each line then. Null if neither [fits]. */
internal fun buttonsPerLine(count: Int, fits: (Int) -> Boolean): Int? = when {
    fits(count) -> count
    count >= 4 && count % 2 == 0 && fits(count / 2) -> count / 2
    else -> null
}

@Composable
private fun widest(labels: List<String>): Dp {
    val measurer = rememberTextMeasurer()
    val style = MaterialTheme.typography.labelLarge
    val widest = labels.maxOf { measurer.measure(it, style, maxLines = 1).size.width }
    return with(LocalDensity.current) { widest.toDp() }
}

@Composable
private fun Buttons(labels: List<String>, perLine: Int, selected: Int, onSelect: (Int) -> Unit, enabled: Boolean) =
    Column(Modifier.selectableGroup(), verticalArrangement = Arrangement.spacedBy(Spacing.xs)) {
        labels.indices.chunked(perLine).forEach { line ->
            Row(horizontalArrangement = Arrangement.spacedBy(ButtonGroupDefaults.ConnectedSpaceBetween)) {
                line.forEach { index ->
                    val shapes = when (index) {
                        line.first() -> ButtonGroupDefaults.connectedLeadingButtonShapes()
                        line.last() -> ButtonGroupDefaults.connectedTrailingButtonShapes()
                        else -> ButtonGroupDefaults.connectedMiddleButtonShapes()
                    }
                    ChoiceButton(labels[index], index == selected, { onSelect(index) }, enabled, shapes, Modifier.weight(1f))
                }
            }
        }
    }

@Composable
private fun ChoiceButton(
    label: String,
    selected: Boolean,
    onSelect: () -> Unit,
    enabled: Boolean,
    shapes: ToggleButtonShapes,
    modifier: Modifier = Modifier,
) {
    val haptics = LocalHapticFeedback.current
    ToggleButton(
        checked = selected,
        onCheckedChange = {
            haptics.performHapticFeedback(HapticFeedbackType.SegmentTick)
            onSelect()
        },
        modifier = modifier.heightIn(min = 48.dp).semantics { role = Role.RadioButton },
        enabled = enabled,
        shapes = shapes,
        colors = ToggleButtonDefaults.colors(containerColor = OnionHopTheme.colors.card),
        contentPadding = PaddingValues(horizontal = SidePadding),
    ) { Text(label, style = MaterialTheme.typography.labelLarge, maxLines = 1) }
}

@Composable
private fun ChoiceRows(labels: List<String>, selected: Int, onSelect: (Int) -> Unit, enabled: Boolean) =
    Column(Modifier.selectableGroup(), verticalArrangement = Arrangement.spacedBy(RowGap)) {
        labels.forEachIndexed { index, label ->
            ChoiceRow(
                title = label,
                selected = index == selected,
                onSelect = { onSelect(index) },
                position = RowPosition(index, labels.size),
                enabled = enabled,
            )
        }
    }
