package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.countryName
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.chosenBridgeLines
import io.github.center2055.onionhop.settings.ownBridgeLines
import io.github.center2055.onionhop.textLocale
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.components.ChoiceRow
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SectionHeader
import io.github.center2055.onionhop.ui.leftToRight
import io.github.center2055.onionhop.ui.theme.OnionHopTheme

/** The way into Tor. With [needsReconnect] the connection still uses another one than the settings say. */
@Composable
fun BridgeScreen(
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onOpen: (Destination) -> Unit,
    onBack: () -> Unit,
) {
    var isAskingTor by rememberSaveable { mutableStateOf(false) }
    ScreenFrame(
        title = stringResource(R.string.bridge_title),
        onBack = onBack,
        notice = if (needsReconnect) ({ ReconnectOffer(actions::reconnect) }) else null,
    ) { padding ->
        BridgeChoices(settings, onChange, onOpen, onAskTor = { isAskingTor = true }, padding)
    }
    if (isAskingTor) {
        AskTorSheet(actions::askForBridges, onConnect = null, onDismiss = { isAskingTor = false })
    }
}

@Composable
private fun BridgeChoices(
    settings: Settings,
    onChange: ChangeSettings,
    onOpen: (Destination) -> Unit,
    onAskTor: () -> Unit,
    padding: PaddingValues,
) {
    val current = remember(settings) { settings.bridgeChoice }
    val ownCount = remember(settings.ownBridges) { settings.ownBridgeLines().size }
    val chosenOwn = remember(settings) { settings.chosenBridgeLines() }
    Column(
        Modifier.verticalScroll(rememberScrollState()).padding(padding),
        verticalArrangement = Arrangement.spacedBy(RowGap),
    ) {
        Intro(stringResource(R.string.bridge_intro))
        Column(Modifier.selectableGroup(), Arrangement.spacedBy(RowGap)) {
            BridgeChoice.entries.forEach { choice ->
                ChoiceRow(
                    title = stringResource(choice.title),
                    selected = choice == current,
                    onSelect = {
                        if (choice == BridgeChoice.OWN && ownCount == 0) onOpen(Destination.OWN_BRIDGES)
                        else onChange { it.with(choice) }
                    },
                    position = RowPosition(choice.ordinal, BridgeChoice.entries.size),
                    hint = choice.hint?.let { stringResource(it) } ?: ownBridgesHint(chosenOwn, ownCount),
                )
            }
        }
        SectionHeader(stringResource(R.string.bridge_more))
        LinkRow(
            title = stringResource(R.string.scan_title),
            onClick = { onOpen(Destination.SCAN) },
            position = RowPosition(0, 4),
            hint = stringResource(R.string.scan_hint),
        )
        LinkRow(stringResource(R.string.bridge_edit_own), { onOpen(Destination.OWN_BRIDGES) }, RowPosition(1, 4))
        LinkRow(
            title = stringResource(R.string.bridge_ask),
            onClick = onAskTor,
            position = RowPosition(2, 4),
            hint = stringResource(R.string.bridge_ask_hint),
        )
        LinkRow(
            title = settings.country?.let { countryName(it, textLocale()) }
                ?: stringResource(R.string.country_automatic),
            onClick = { onOpen(Destination.COUNTRY) },
            position = RowPosition(3, 4),
            label = stringResource(R.string.country_title),
        )
    }
}

@Composable
private fun ownBridgesHint(chosen: List<BridgeLine>, count: Int): String = when {
    count == 0 -> stringResource(R.string.bridge_own_none)
    chosen.isEmpty() -> pluralStringResource(R.plurals.bridge_own_count, count, count)
    chosen.size == 1 -> leftToRight(chosen.single().place)
    else -> stringResource(R.string.bridge_own_chosen, chosen.size, count)
}

@Preview(heightDp = 1100)
@Preview(heightDp = 1800, fontScale = 2f, locale = "fa")
@Composable
private fun BridgeChoicesPreview() = OnionHopTheme {
    ScreenFrame("Bridge", onBack = {}) { BridgeChoices(Settings(country = "ir"), {}, {}, {}, it) }
}
