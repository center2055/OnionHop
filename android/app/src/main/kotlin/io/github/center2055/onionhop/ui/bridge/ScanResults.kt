package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.CheckedBridge
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.label
import io.github.center2055.onionhop.ui.components.CheckRow
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.SectionHeader
import io.github.center2055.onionhop.ui.leftToRight

/** The [answers], fastest first. Those not in [unsaved] are among the user's bridges already, so there is nothing to choose. */
internal fun LazyListScope.scanResults(
    answers: List<CheckedBridge>,
    unsaved: Set<BridgeLine>,
    unwanted: Set<BridgeLine>,
    onWant: (BridgeLine, isWanted: Boolean) -> Unit,
) {
    if (answers.isEmpty()) return
    item(key = "answers") { SectionHeader(pluralStringResource(R.plurals.scan_answers, answers.size, answers.size)) }
    itemsIndexed(answers, key = { _, answer -> answer.bridge.raw }) { index, (bridge, _, millis) ->
        val isSaved = bridge !in unsaved
        CheckRow(
            title = leftToRight(bridge.place),
            checked = isSaved || bridge !in unwanted,
            onCheckedChange = { onWant(bridge, it) },
            position = RowPosition(index, answers.size),
            label = stringResource(bridge.transport.label),
            hint = bridgeHint(
                bridge,
                millis?.let { stringResource(if (isSaved) R.string.scan_answer_saved else R.string.scan_answer, it) },
            ),
            enabled = !isSaved,
        )
    }
}
