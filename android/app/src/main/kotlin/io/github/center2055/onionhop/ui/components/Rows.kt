package io.github.center2055.onionhop.ui.components

import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.ListItemColors
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.ListItemShapes
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.SegmentedListItem
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Immutable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

/** Where a row stands in its group: the outer corners of a group are rounder than the inner ones. */
@Immutable
data class RowPosition(val index: Int, val count: Int, val side: Side? = null) {
    /** For two rows that share a line as tiles. */
    enum class Side { START, END }

    companion object {
        val Single = RowPosition(0, 1)
    }
}

/** The space between the rows of one group, for `Arrangement.spacedBy`. */
val RowGap = ListItemDefaults.SegmentedGap

/**
 * Opens something. [label] names the setting if [title] is its value. What the opened page shows in full can be cut
 * here: the title with [isOneLine] and the [hint] with [isHintOneLine].
 */
@Composable
fun LinkRow(
    title: String,
    onClick: () -> Unit,
    position: RowPosition,
    modifier: Modifier = Modifier,
    label: String? = null,
    hint: String? = null,
    isOneLine: Boolean = false,
    isHintOneLine: Boolean = false,
) = SegmentedListItem(
    onClick = onClick,
    shapes = position.shapes(),
    modifier = modifier.rowSize(isTall = label != null).semantics { role = Role.Button },
    trailingContent = if (position.side == null) {
        { Icon(painterResource(R.drawable.ic_chevron), contentDescription = null) }
    } else {
        null // A tile needs the width for its words.
    },
    overlineContent = label?.let { { RowLabel(it) } },
    supportingContent = hint?.let { { RowHint(it, maxLines = if (isHintOneLine) 1 else Int.MAX_VALUE) } },
    verticalAlignment = Alignment.CenterVertically,
    colors = rowColors(),
) { RowTitle(title, maxLines = if (isOneLine) 1 else Int.MAX_VALUE) }

/**
 * Does something right here, without opening anything. While it [isBusy] or is not [enabled], its words stay readable:
 * they say why.
 */
@Composable
fun ActionRow(
    title: String,
    onClick: () -> Unit,
    position: RowPosition,
    modifier: Modifier = Modifier,
    hint: String? = null,
    enabled: Boolean = true,
    isBusy: Boolean = false,
) = SegmentedListItem(
    onClick = onClick,
    shapes = position.shapes(),
    modifier = modifier.rowSize().semantics { role = Role.Button },
    enabled = enabled && !isBusy,
    trailingContent = if (isBusy) ({ CircularProgressIndicator(Modifier.size(24.dp).clearAndSetSemantics {}) }) else null,
    supportingContent = hint?.let { { RowHint(it) } },
    verticalAlignment = Alignment.CenterVertically,
    colors = rowColors().let { it.copy(disabledSupportingContentColor = it.supportingContentColor) },
) { RowTitle(title) }

/** Something new that the user can also turn down for good. */
@Composable
fun OfferRow(
    title: String,
    onAccept: () -> Unit,
    dismissLabel: String,
    onDismiss: () -> Unit,
    position: RowPosition,
    modifier: Modifier = Modifier,
    hint: String? = null,
) = SegmentedListItem(
    onClick = onAccept,
    shapes = position.shapes(),
    modifier = modifier.rowSize().semantics { role = Role.Button },
    trailingContent = {
        IconButton(onDismiss) { Icon(painterResource(R.drawable.ic_close), contentDescription = dismissLabel) }
    },
    supportingContent = hint?.let { { RowHint(it) } },
    verticalAlignment = Alignment.CenterVertically,
    colors = rowColors(),
) { RowTitle(title) }

/** The whole row is the switch. */
@Composable
fun SwitchRow(
    title: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit,
    position: RowPosition,
    modifier: Modifier = Modifier,
    hint: String? = null,
    enabled: Boolean = true,
    leading: @Composable (() -> Unit)? = null,
) {
    val haptics = LocalHapticFeedback.current
    SegmentedListItem(
        checked = checked,
        onCheckedChange = {
            haptics.performHapticFeedback(if (it) HapticFeedbackType.ToggleOn else HapticFeedbackType.ToggleOff)
            onCheckedChange(it)
        },
        shapes = position.shapes(),
        modifier = modifier.rowSize().semantics { role = Role.Switch },
        enabled = enabled,
        leadingContent = leading,
        trailingContent = { Switch(checked, onCheckedChange = null, enabled = enabled) },
        supportingContent = hint?.let { { RowHint(it) } },
        verticalAlignment = Alignment.CenterVertically,
        // The switch already shows whether it is on. A second colour for the row would be too loud in long lists.
        colors = rowColors(selected = OnionHopTheme.colors.card),
    ) { RowTitle(title) }
}

/** One of several things, of which the user can choose any. [label] says what kind of thing it is. */
@Composable
fun CheckRow(
    title: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit,
    position: RowPosition,
    modifier: Modifier = Modifier,
    label: String? = null,
    hint: String? = null,
    enabled: Boolean = true,
    trailing: @Composable (() -> Unit)? = null,
) = SegmentedListItem(
    checked = checked,
    onCheckedChange = onCheckedChange,
    shapes = position.shapes(),
    modifier = modifier.rowSize(isTall = label != null).semantics { role = Role.Checkbox },
    enabled = enabled,
    leadingContent = { Checkbox(checked, onCheckedChange = null, enabled = enabled) },
    trailingContent = trailing,
    overlineContent = label?.let { { RowLabel(it) } },
    supportingContent = hint?.let { { RowHint(it) } },
    verticalAlignment = Alignment.CenterVertically,
    colors = rowColors(selected = OnionHopTheme.colors.card)
        .let { it.copy(disabledSupportingContentColor = it.supportingContentColor) },
) { RowTitle(title) }

/** One of several choices, of which exactly one is [selected]. [label] says what kind of thing it is. */
@Composable
fun ChoiceRow(
    title: String,
    selected: Boolean,
    onSelect: () -> Unit,
    position: RowPosition,
    modifier: Modifier = Modifier,
    label: String? = null,
    hint: String? = null,
    enabled: Boolean = true,
    trailing: @Composable (() -> Unit)? = null,
) {
    val haptics = LocalHapticFeedback.current
    SegmentedListItem(
        selected = selected,
        onClick = {
            haptics.performHapticFeedback(HapticFeedbackType.SegmentTick)
            onSelect()
        },
        shapes = position.shapes(),
        modifier = modifier.rowSize(isTall = label != null),
        enabled = enabled,
        leadingContent = { RadioButton(selected, onClick = null, enabled = enabled) },
        trailingContent = trailing,
        overlineContent = label?.let { { RowLabel(it) } },
        supportingContent = hint?.let { { RowHint(it) } },
        verticalAlignment = Alignment.CenterVertically,
        colors = rowColors(),
    ) { RowTitle(title) }
}

@Composable
private fun RowTitle(text: String, maxLines: Int = Int.MAX_VALUE) =
    Text(text, maxLines = maxLines, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyLarge)

@Composable
private fun RowLabel(text: String) = Text(text, style = MaterialTheme.typography.labelLarge)

@Composable
private fun RowHint(text: String, maxLines: Int = Int.MAX_VALUE) =
    Text(text, maxLines = maxLines, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium)

@Composable
private fun RowPosition.shapes(): ListItemShapes {
    val shapes = ListItemDefaults.segmentedShapes(index, count)
    if (side == null) return shapes
    val outer = MaterialTheme.shapes.large
    val inner = MaterialTheme.shapes.extraSmall
    val isFirst = index == 0
    val isLast = index == count - 1
    return shapes.copy(
        shape = RoundedCornerShape(
            topStart = (if (isFirst && side == RowPosition.Side.START) outer else inner).topStart,
            topEnd = (if (isFirst && side == RowPosition.Side.END) outer else inner).topEnd,
            bottomEnd = (if (isLast && side == RowPosition.Side.END) outer else inner).bottomEnd,
            bottomStart = (if (isLast && side == RowPosition.Side.START) outer else inner).bottomStart,
        ),
    )
}

@Composable
private fun rowColors(
    selected: Color = MaterialTheme.colorScheme.secondaryContainer,
): ListItemColors = ListItemDefaults.segmentedColors(
    containerColor = OnionHopTheme.colors.card,
    disabledContainerColor = OnionHopTheme.colors.card,
    selectedContainerColor = selected,
)

private fun Modifier.rowSize(isTall: Boolean = false) = heightIn(min = if (isTall) 68.dp else 56.dp)
