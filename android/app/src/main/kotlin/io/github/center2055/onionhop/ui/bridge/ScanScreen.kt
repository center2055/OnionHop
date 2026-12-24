package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.tooling.preview.Preview
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import io.github.center2055.onionhop.OnionHopApp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.ScanPhase
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.without
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ownBridgeLines
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.components.ActionRow
import io.github.center2055.onionhop.ui.components.ChoiceButtons
import io.github.center2055.onionhop.ui.components.Intro
import io.github.center2055.onionhop.ui.components.LinkRow
import io.github.center2055.onionhop.ui.components.MainButton
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.components.RowGap
import io.github.center2055.onionhop.ui.components.RowPosition
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.Spacing
import kotlinx.coroutines.launch

/**
 * Finds bridges that answer on this network, among those the app knows. It scans only while somebody looks at it. With
 * [needsReconnect] the connection does not use the latest changes yet.
 */
@Composable
fun ScanScreen(
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onBack: () -> Unit,
) {
    val app = LocalContext.current.applicationContext as OnionHopApp
    val model = viewModel {
        ScanViewModel(app.bridges, app.refresher, app::likelyCountry, app.servers, app.networks, app::log)
    }
    OnLeave(model::stop)
    val scan by model.scan.collectAsStateWithLifecycle()
    val unwanted by model.unwanted.collectAsStateWithLifecycle()
    val lists by model.lists.collectAsStateWithLifecycle()
    ScanContent(
        scan, unwanted, lists, model::start, model::stop, model::want, model::renewLists, needsReconnect, actions,
        settings, onChange, onBack,
    )
}

@Composable
internal fun ScanContent(
    scan: ScanState,
    unwanted: Set<BridgeLine>,
    lists: KnownLists,
    onStart: (ScanKind, ignoresSignIn: Boolean) -> Unit,
    onStop: () -> Unit,
    onWant: (BridgeLine, isWanted: Boolean) -> Unit,
    onRenewLists: () -> Unit,
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onBack: () -> Unit,
) {
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val resources = LocalResources.current
    var kind by rememberSaveable { mutableStateOf(ScanKind.ALL) }
    var isAskingTor by rememberSaveable { mutableStateOf(false) }
    val unsaved = remember(scan, settings.ownBridges) {
        scan.answers.map { it.bridge }.without(settings.ownBridgeLines())
    }
    val wanted = unsaved - unwanted

    fun say(text: String) {
        scope.launch { snackbar.showSnackbar(text) }
    }

    fun save() {
        onChange { it.withAddedBridges(wanted.joinToString("\n") { bridge -> bridge.raw }) }
        say(resources.getQuantityString(R.plurals.scan_saved, wanted.size, wanted.size))
    }

    fun useAutomatic() {
        onChange { it.with(BridgeChoice.AUTOMATIC) }
        say(resources.getString(R.string.scan_automatic_done))
    }

    ScreenFrame(
        title = stringResource(R.string.scan_title),
        onBack = onBack,
        snackbar = snackbar,
        notice = if (needsReconnect) ({ ReconnectOffer(actions::reconnect) }) else null,
    ) { padding ->
        LazyColumn(contentPadding = padding, verticalArrangement = Arrangement.spacedBy(RowGap)) {
            item(key = "intro") { Intro(stringResource(R.string.scan_intro)) }
            item(key = "kind") {
                ChoiceButtons(ScanKind.entries, kind, { kind = it }, enabled = !scan.isRunning) { stringResource(it.label) }
            }
            if (kind == ScanKind.VANILLA) item(key = "vanilla") { Intro(stringResource(R.string.scan_vanilla)) }
            item(key = "controls") {
                ScanControls(scan, wanted.size, onStart = { onStart(kind, it) }, onStop, onSave = ::save)
            }
            if (scan.foundOnlyVanilla) item(key = "only vanilla") { Intro(stringResource(R.string.scan_only_vanilla)) }
            if (scan.foundNothing || scan.foundOnlyVanilla) {
                item(key = "other ways") {
                    OtherWays(
                        onUseAutomatic = if (settings.bridgeChoice == BridgeChoice.AUTOMATIC) null else ::useAutomatic,
                        onAskTor = { isAskingTor = true },
                    )
                }
            }
            scanResults(scan.answers, unsaved.toSet(), unwanted, onWant)
            item(key = "lists") { KnownListsSection(lists, onRenewLists) }
        }
    }
    if (isAskingTor) {
        AskTorSheet(actions::askForBridges, onConnect = null, onDismiss = { isAskingTor = false })
    }
}

/** The big button is what most people want next: start, stop, or save what was found. */
@Composable
private fun ScanControls(
    scan: ScanState,
    wantedCount: Int,
    onStart: (ignoresSignIn: Boolean) -> Unit,
    onStop: () -> Unit,
    onSave: () -> Unit,
) = Column(
    Modifier.fillMaxWidth().padding(vertical = Spacing.l),
    verticalArrangement = Arrangement.spacedBy(Spacing.m),
    horizontalAlignment = Alignment.CenterHorizontally,
) {
    val isStuck = scan.phase == ScanPhase.SIGN_IN
    val start = when {
        isStuck && !scan.foundNothing -> R.string.scan_anyway
        scan.phase == ScanPhase.READY -> R.string.scan_start
        else -> R.string.scan_again
    }
    when {
        scan.isRunning -> MainButton(stringResource(R.string.scan_stop), onStop, strong = false)
        wantedCount > 0 -> {
            MainButton(pluralStringResource(R.plurals.scan_save, wantedCount, wantedCount), onSave)
            QuietButton(stringResource(start), { onStart(isStuck) })
        }
        else -> MainButton(stringResource(start), { onStart(isStuck) })
    }
    ScanStatus(scan, R.string.scan_nothing, Modifier.padding(horizontal = Spacing.l))
}

/** For networks on which no bridge that hides Tor answers. [onUseAutomatic] is null if that is in use already. */
@Composable
private fun OtherWays(onUseAutomatic: (() -> Unit)?, onAskTor: () -> Unit) =
    Column(verticalArrangement = Arrangement.spacedBy(RowGap)) {
        val count = if (onUseAutomatic == null) 1 else 2
        if (onUseAutomatic != null) {
            ActionRow(stringResource(R.string.scan_automatic), onUseAutomatic, RowPosition(0, count))
        }
        LinkRow(stringResource(R.string.bridge_ask), onAskTor, RowPosition(count - 1, count))
    }

@Preview(heightDp = 900)
@Preview(heightDp = 1800, fontScale = 2f, locale = "fa")
@Composable
private fun ScanControlsPreview() = OnionHopTheme {
    ScreenFrame("Find working bridges", onBack = {}) { padding ->
        Column(Modifier.padding(padding)) {
            ScanControls(ScanState(ScanPhase.RUNNING, total = 120), wantedCount = 0, {}, {}, {})
            ScanControls(ScanState(ScanPhase.DONE, total = 120), wantedCount = 3, {}, {}, {})
            OtherWays({}, {})
            KnownListsSection(KnownLists(), {})
        }
    }
}
