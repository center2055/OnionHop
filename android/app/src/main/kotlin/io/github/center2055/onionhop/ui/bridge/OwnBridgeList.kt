package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.CheckMemory
import io.github.center2055.onionhop.core.bridge.LastCheck
import io.github.center2055.onionhop.label
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ownBridgeLines
import io.github.center2055.onionhop.ui.components.CheckRow
import io.github.center2055.onionhop.ui.components.ChoiceRow
import io.github.center2055.onionhop.ui.components.EmptyState
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SectionHeader
import io.github.center2055.onionhop.ui.components.SwitchRow
import io.github.center2055.onionhop.ui.leftToRight
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing

/**
 * What there is comes first, and below it [input], where new bridges come from. [check] tells which of the [bridges]
 * answer. If they [areUsed], then only the [chosen] ones, or if there are none all of them.
 */
@Composable
internal fun OwnBridgeList(
    bridges: List<BridgeLine>,
    areUsed: Boolean,
    onUse: (Boolean) -> Unit,
    chosen: List<BridgeLine>,
    onChooseAll: () -> Unit,
    onToggle: (BridgeLine) -> Unit,
    checks: CheckMemory,
    onEdit: (BridgeLine) -> Unit,
    padding: PaddingValues,
    state: LazyListState,
    check: @Composable () -> Unit,
    input: @Composable () -> Unit,
) = LazyColumn(state = state, contentPadding = padding, verticalArrangement = Arrangement.spacedBy(RowGap)) {
    if (bridges.isEmpty()) {
        item(INPUT) { Input(input) }
        item { EmptyState(stringResource(R.string.own_bridges_none)) }
        return@LazyColumn
    }
    item {
        val hint = stringResource(R.string.own_bridges_use_hint)
        val hideTor = bridges.all { it.transport.isPluggable }
        SwitchRow(
            title = stringResource(R.string.own_bridges_use),
            checked = areUsed,
            onCheckedChange = onUse,
            position = RowPosition.Single,
            hint = if (hideTor) hint else "$hint ${stringResource(R.string.own_bridges_vanilla)}",
        )
    }
    item { SectionHeader(pluralStringResource(R.plurals.own_bridges_count, bridges.size, bridges.size)) }
    // With a single bridge there is nothing to choose.
    val above = if (bridges.size > 1) 1 else 0
    if (above > 0) {
        item {
            ChoiceRow(
                title = stringResource(R.string.own_bridges_all),
                selected = areUsed && chosen.isEmpty(),
                onSelect = onChooseAll,
                position = RowPosition(0, above + bridges.size),
                hint = stringResource(R.string.own_bridges_all_hint),
            )
        }
    }
    itemsIndexed(bridges, key = { _, bridge -> bridge.raw }) { index, bridge ->
        val place = leftToRight(bridge.place)
        val position = RowPosition(above + index, above + bridges.size)
        val label = stringResource(bridge.transport.label)
        val hint = bridgeHint(bridge, checks.of(bridge)?.let { lastCheckText(it) })
        val edit = @Composable {
            IconButton({ onEdit(bridge) }) {
                Icon(painterResource(R.drawable.ic_edit), stringResource(R.string.own_bridges_edit_one, place))
            }
        }
        if (bridges.size == 1) {
            ChoiceRow(place, areUsed, onChooseAll, position, label = label, hint = hint, trailing = edit)
        } else {
            val isChosen = areUsed && bridge in chosen
            CheckRow(place, isChosen, { onToggle(bridge) }, position, label = label, hint = hint, trailing = edit)
        }
    }
    item { Box(Modifier.padding(top = Spacing.m)) { check() } }
    item { SectionHeader(stringResource(R.string.own_bridges_add_more)) }
    item(INPUT) { Input(input) }
}

/** What stands below a [bridge]: how it [answered], and whether the provider can see Tor. */
@Composable
internal fun bridgeHint(bridge: BridgeLine, answered: String?): String? {
    val warning = if (bridge.transport.isPluggable) null else stringResource(R.string.bridge_shows_tor)
    return listOfNotNull(answered, warning).joinToString("\n").ifEmpty { null }
}

private const val INPUT = "input"

/** Where the input is in a list with [bridgeCount] bridges. */
internal fun inputIndex(bridgeCount: Int): Int = when (bridgeCount) {
    0 -> 0
    1 -> 5 // Switch, header, bridge, check and header.
    else -> bridgeCount + 5 // The choice to use all of them is there too.
}

@Composable
private fun Input(fields: @Composable () -> Unit) = Column {
    Intro(stringResource(R.string.own_bridges_intro))
    fields()
}

/** For people without a bridge of their own. */
@Composable
internal fun MoreBridges(onScan: () -> Unit, onTelegram: () -> Unit) =
    Column(Modifier.padding(bottom = Spacing.l), Arrangement.spacedBy(RowGap)) {
        LinkRow(
            title = stringResource(R.string.scan_title),
            onClick = onScan,
            position = RowPosition(0, 2),
            hint = stringResource(R.string.scan_hint),
        )
        LinkRow(
            title = stringResource(R.string.own_bridges_telegram),
            onClick = onTelegram,
            position = RowPosition(1, 2),
            hint = stringResource(R.string.own_bridges_telegram_hint),
        )
    }

@Preview
@Preview(fontScale = 2f, locale = "fa")
@Composable
private fun OwnBridgeListPreview() = OnionHopTheme {
    ScreenFrame("Your bridges", onBack = {}) { padding ->
        val lines = "obfs4 192.0.2.1:443 0123456789012345678901234567890123456789 cert=${"A".repeat(70)} iat-mode=0\n" +
            "webtunnel [2001:db8::1]:443 0123456789012345678901234567890123456789 url=https://example.com/path ver=0.0.3"
        val bridges = Settings(ownBridges = lines).ownBridgeLines()
        val checks = CheckMemory().with(bridges.associateWith { LastCheck(0, answered = true, millis = 45) })
        OwnBridgeList(
            bridges, areUsed = true, {}, chosen = bridges.takeLast(1), {}, {}, checks, {}, padding, rememberLazyListState(), check = { OwnBridgeCheck(ScanState(), 0, {}, {}, {}) },
        ) {
            BridgeField("obfs4 192.0.2.1", {}, rejectedLines("obfs4 192.0.2.1"))
            MoreBridges({}, {})
        }
    }
}
