package io.github.center2055.onionhop.ui.apps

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
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.ui.components.ChoiceRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

private val SidePadding = 12.dp

/** Three buttons side by side, or below each other if the words of a language or a large font need the space. */
@Composable
internal fun ModePicker(selected: AppMode, onSelect: (AppMode) -> Unit) = BoxWithConstraints {
    val count = AppMode.entries.size
    val buttonWidth = (maxWidth - ButtonGroupDefaults.ConnectedSpaceBetween * (count - 1)) / count
    if (widestLabel() + SidePadding * 2 <= buttonWidth) {
        ModeButtons(selected, onSelect)
    } else {
        ModeRows(selected, onSelect)
    }
}

@Composable
private fun widestLabel(): Dp {
    val measurer = rememberTextMeasurer()
    val style = MaterialTheme.typography.labelLarge
    val widest = AppMode.entries.maxOf { measurer.measure(stringResource(it.label), style, maxLines = 1).size.width }
    return with(LocalDensity.current) { widest.toDp() }
}

@Composable
private fun ModeButtons(selected: AppMode, onSelect: (AppMode) -> Unit) = Row(
    Modifier.selectableGroup(),
    horizontalArrangement = Arrangement.spacedBy(ButtonGroupDefaults.ConnectedSpaceBetween),
) {
    val haptics = LocalHapticFeedback.current
    for (mode in AppMode.entries) {
        ToggleButton(
            checked = mode == selected,
            onCheckedChange = {
                haptics.performHapticFeedback(HapticFeedbackType.SegmentTick)
                onSelect(mode)
            },
            modifier = Modifier.weight(1f).heightIn(min = 48.dp).semantics { role = Role.RadioButton },
            shapes = when (mode) {
                AppMode.entries.first() -> ButtonGroupDefaults.connectedLeadingButtonShapes()
                AppMode.entries.last() -> ButtonGroupDefaults.connectedTrailingButtonShapes()
                else -> ButtonGroupDefaults.connectedMiddleButtonShapes()
            },
            colors = ToggleButtonDefaults.colors(containerColor = OnionHopTheme.colors.card),
            contentPadding = PaddingValues(horizontal = SidePadding),
        ) { Text(stringResource(mode.label), style = MaterialTheme.typography.labelLarge, maxLines = 1) }
    }
}

@Composable
private fun ModeRows(selected: AppMode, onSelect: (AppMode) -> Unit) =
    Column(Modifier.selectableGroup(), verticalArrangement = Arrangement.spacedBy(RowGap)) {
        for (mode in AppMode.entries) {
            ChoiceRow(
                title = stringResource(mode.label),
                selected = mode == selected,
                onSelect = { onSelect(mode) },
                position = RowPosition(mode.ordinal, AppMode.entries.size),
            )
        }
    }
