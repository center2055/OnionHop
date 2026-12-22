package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.checkPastedText
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.components.SheetFrame
import io.github.center2055.onionhop.ui.theme.Spacing

/** [onSave] gets text in which every line is a usable bridge. */
@Composable
internal fun EditBridgeSheet(bridge: BridgeLine, onSave: (String) -> Unit, onDelete: () -> Unit, onDismiss: () -> Unit) =
    SheetFrame(stringResource(R.string.own_bridges_edit), onDismiss) {
        var text by rememberSaveable(bridge.raw) { mutableStateOf(bridge.raw) }
        var showsProblems by rememberSaveable { mutableStateOf(false) }
        val rejected = rejectedLines(text)

        BridgeField(text, { text = it }, if (showsProblems) rejected else emptyList())
        FlowRow(horizontalArrangement = Arrangement.spacedBy(Spacing.s), verticalArrangement = Arrangement.spacedBy(Spacing.s)) {
            QuietButton(
                stringResource(R.string.own_bridges_save),
                onClick = { if (rejected.isEmpty()) onSave(text) else showsProblems = true },
                enabled = checkPastedText(text).isNotEmpty(),
            )
            QuietButton(stringResource(R.string.own_bridges_delete), onDelete)
        }
    }
