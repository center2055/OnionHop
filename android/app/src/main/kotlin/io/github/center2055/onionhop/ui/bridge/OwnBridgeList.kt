package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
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

/** [input] is where new bridges come from, and [check] tells which of the [bridges] answer. */
@Composable
internal fun OwnBridgeList(
    bridges: List<BridgeLine>,
    areUsed: Boolean,
    onUse: (Boolean) -> Unit,
    checks: CheckMemory,
    onEdit: (BridgeLine) -> Unit,
    padding: PaddingValues,
    check: @Composable () -> Unit,
    input: @Composable () -> Unit,
) = LazyColumn(contentPadding = padding, verticalArrangement = Arrangement.spacedBy(RowGap)) {
    item { Intro(stringResource(R.string.own_bridges_intro)) }
    item { input() }
    if (bridges.isEmpty()) {
        item { EmptyState(stringResource(R.string.own_bridges_none)) }
        return@LazyColumn
    }
    item {
        SwitchRow(
            title = stringResource(R.string.own_bridges_use),
            checked = areUsed,
            onCheckedChange = onUse,
            position = RowPosition.Single,
            hint = stringResource(R.string.own_bridges_use_hint),
        )
    }
    item { SectionHeader(pluralStringResource(R.plurals.own_bridges_count, bridges.size, bridges.size)) }
    item { check() }
    itemsIndexed(bridges, key = { _, bridge -> bridge.raw }) { index, bridge ->
        LinkRow(
            title = leftToRight(bridge.place),
            onClick = { onEdit(bridge) },
            position = RowPosition(index, bridges.size),
            label = stringResource(bridge.transport.label),
            hint = checks.of(bridge)?.let { lastCheckText(it) },
        )
    }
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
        val lines = "webtunnel [2001:db8::1]:443 0123456789012345678901234567890123456789 url=https://example.com/path ver=0.0.3"
        val bridges = Settings(ownBridges = lines).ownBridgeLines()
        val checks = CheckMemory().with(bridges.associateWith { LastCheck(0, answered = true, millis = 45) })
        OwnBridgeList(
            bridges, areUsed = true, {}, checks, {}, padding, check = { OwnBridgeCheck(ScanState(), 0, {}, {}, {}) },
        ) {
            BridgeField("obfs4 192.0.2.1", {}, rejectedLines("obfs4 192.0.2.1"))
            MoreBridges({}, {})
        }
    }
}
