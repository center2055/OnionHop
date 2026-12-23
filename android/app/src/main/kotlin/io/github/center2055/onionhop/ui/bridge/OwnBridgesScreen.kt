package io.github.center2055.onionhop.ui.bridge

import android.content.res.Resources
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.SnackbarResult
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalClipboard
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ownBridgeLines
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.components.EmptyState
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.components.SectionHeader
import io.github.center2055.onionhop.ui.components.SwitchRow
import io.github.center2055.onionhop.ui.leftToRight
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.tryToBrowse
import kotlinx.coroutines.launch

/** The bot of the Tor Project. The browser opens this address if Telegram is missing. */
private const val TELEGRAM_BOT = "https://t.me/GetBridgesBot"

/** Bridges the user got from somebody. With [needsReconnect] the connection does not use the latest changes yet. */
@Composable
fun OwnBridgesScreen(
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onBack: () -> Unit,
) {
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    val clipboard = LocalClipboard.current
    val resources = LocalResources.current
    val bridges = remember(settings.ownBridges) { settings.ownBridgeLines() }
    var draft by rememberSaveable { mutableStateOf("") }
    var showsProblems by rememberSaveable { mutableStateOf(false) }
    var editing by rememberSaveable { mutableStateOf<String?>(null) }

    /** What cannot be used stays in the field, so that it can be corrected there. */
    fun add(text: String) {
        val added = settings.withAddedBridges(text).ownBridgeLines().size - bridges.size
        onChange { it.withAddedBridges(text) }
        val rejected = rejectedLines(text)
        draft = rejected.joinToString("\n") { it.text }
        showsProblems = rejected.isNotEmpty()
        if (added > 0 || rejected.isEmpty()) scope.launch { snackbar.showSnackbar(resources.addedMessage(added)) }
    }

    fun paste() {
        scope.launch {
            val pasted = clipboard.getClipEntry()?.clipData?.getItemAt(0)?.text
            if (pasted.isNullOrBlank()) snackbar.showSnackbar(resources.getString(R.string.own_bridges_nothing_to_paste))
            else add("$draft\n$pasted")
        }
    }

    fun askOnTelegram() {
        if (!context.tryToBrowse(TELEGRAM_BOT)) {
            scope.launch { snackbar.showSnackbar(resources.getString(R.string.about_no_browser)) }
        }
    }

    fun delete(bridge: BridgeLine) {
        val before = settings
        onChange { it.withoutBridge(bridge) }
        scope.launch {
            val answer = snackbar.showSnackbar(
                resources.getString(R.string.own_bridges_deleted),
                resources.getString(R.string.own_bridges_undo),
            )
            if (answer == SnackbarResult.ActionPerformed) {
                onChange { it.copy(ownBridges = before.ownBridges, useOwnBridges = before.useOwnBridges) }
            }
        }
    }

    ScreenFrame(
        title = stringResource(R.string.own_bridges_title),
        onBack = onBack,
        snackbar = snackbar,
        notice = if (needsReconnect) ({ ReconnectOffer(actions::reconnect) }) else null,
    ) { padding ->
        OwnBridgeList(
            bridges = bridges,
            areUsed = settings.bridgeChoice == BridgeChoice.OWN,
            onUse = { use -> onChange { it.copy(useOwnBridges = use) } },
            onEdit = { editing = it.raw },
            padding = padding,
        ) {
            BridgeField(draft, { draft = it }, if (showsProblems) rejectedLines(draft) else emptyList())
            FlowRow(
                Modifier.padding(top = Spacing.s, bottom = Spacing.l),
                horizontalArrangement = Arrangement.spacedBy(Spacing.s),
            ) {
                QuietButton(stringResource(R.string.own_bridges_paste), ::paste)
                QuietButton(stringResource(R.string.own_bridges_add), { add(draft) }, enabled = draft.isNotBlank())
            }
            LinkRow(
                title = stringResource(R.string.own_bridges_telegram),
                onClick = ::askOnTelegram,
                position = RowPosition.Single,
                modifier = Modifier.padding(bottom = Spacing.l),
                hint = stringResource(R.string.own_bridges_telegram_hint),
            )
        }
    }

    val edited = bridges.find { it.raw == editing } ?: return
    EditBridgeSheet(
        bridge = edited,
        onSave = { text ->
            onChange { it.withReplacedBridge(edited, text) }
            editing = null
        },
        onDelete = {
            delete(edited)
            editing = null
        },
        onDismiss = { editing = null },
    )
}

private fun Resources.addedMessage(count: Int): String =
    if (count == 0) getString(R.string.own_bridges_known) else getQuantityString(R.plurals.own_bridges_added, count, count)

@Composable
private fun OwnBridgeList(
    bridges: List<BridgeLine>,
    areUsed: Boolean,
    onUse: (Boolean) -> Unit,
    onEdit: (BridgeLine) -> Unit,
    padding: PaddingValues,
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
    itemsIndexed(bridges, key = { _, bridge -> bridge.raw }) { index, bridge ->
        LinkRow(
            title = leftToRight(bridge.place),
            onClick = { onEdit(bridge) },
            position = RowPosition(index, bridges.size),
            label = stringResource(BridgeChoice.entries.first { it.transport == bridge.transport }.title),
        )
    }
}

@Preview
@Preview(fontScale = 2f, locale = "fa")
@Composable
private fun OwnBridgeListPreview() = OnionHopTheme {
    ScreenFrame("Your bridges", onBack = {}) { padding ->
        val lines = "webtunnel [2001:db8::1]:443 0123456789012345678901234567890123456789 url=https://example.com/path ver=0.0.3"
        OwnBridgeList(Settings(ownBridges = lines).ownBridgeLines(), areUsed = true, {}, {}, padding) {
            BridgeField("obfs4 192.0.2.1", {}, rejectedLines("obfs4 192.0.2.1"))
        }
    }
}
