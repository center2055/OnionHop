package io.github.center2055.onionhop.ui.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import io.github.center2055.onionhop.ui.components.ChoiceRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.SheetFrame

/** A short list of choices, each with its name. */
@Composable
internal fun <T> ChoiceSheet(
    title: String,
    choices: List<Pair<T, String>>,
    selected: T,
    onSelect: (T) -> Unit,
    onDismiss: () -> Unit,
) = SheetFrame(title, onDismiss) {
    Column(Modifier.selectableGroup(), Arrangement.spacedBy(RowGap)) {
        choices.forEachIndexed { index, (choice, name) ->
            ChoiceRow(name, choice == selected, { onSelect(choice) }, RowPosition(index, choices.size))
        }
    }
}
