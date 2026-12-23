package io.github.center2055.onionhop.ui.bridge

import android.content.res.Resources
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.SnackbarResult
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalClipboard
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.OnionHopApp
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.ScanState
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.CheckMemory
import io.github.center2055.onionhop.settings.ChangeSettings
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.chosenBridgeLine
import io.github.center2055.onionhop.settings.ownBridgeLines
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.Destination
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.components.ScreenFrame
import io.github.center2055.onionhop.ui.theme.Spacing
import io.github.center2055.onionhop.ui.tryToBrowse
import kotlinx.coroutines.launch

/** The bot of the Tor Project. The browser opens this address if Telegram is missing. */
private const val TELEGRAM_BOT = "https://t.me/GetBridgesBot"

/** Bridges the user got from somebody. With [needsReconnect] the connection does not use the latest changes yet. */
@Composable
fun OwnBridgesScreen(
    connection: ConnectionState,
    lockdown: Boolean,
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onOpen: (Destination) -> Unit,
    onBack: () -> Unit,
) {
    val app = LocalContext.current.applicationContext as OnionHopApp
    val model = viewModel { OwnBridgesViewModel(app.lastChecks, app.servers, app.networks, app::log) }
    val bridges = remember(settings.ownBridges) { settings.ownBridgeLines() }
    LaunchedEffect(model) { model.forgetAllBut(bridges) } // in case the app was killed on this screen
    OnLeave {
        model.stop()
        model.forgetAllBut(bridges)
    }
    val scan by model.scan.collectAsStateWithLifecycle()
    val checks by model.checks.collectAsStateWithLifecycle()
    OwnBridgesContent(
        bridges, scan, checks, model::check, model::stop, connection, lockdown, needsReconnect, actions, settings, onChange,
        onOpen, onBack,
    )
}

/** [checks] has the last result for each bridge, and [scan] is the check that runs or has just ended. */
@Composable
internal fun OwnBridgesContent(
    bridges: List<BridgeLine>,
    scan: ScanState,
    checks: CheckMemory,
    onCheck: (List<BridgeLine>, ignoresSignIn: Boolean) -> Unit,
    onStop: () -> Unit,
    connection: ConnectionState,
    lockdown: Boolean,
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
    onOpen: (Destination) -> Unit,
    onBack: () -> Unit,
) {
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    val clipboard = LocalClipboard.current
    val resources = LocalResources.current
    val silent = remember(scan, bridges) { scan.silentAmong(bridges) }
    var draft by rememberSaveable { mutableStateOf("") }
    var showsProblems by rememberSaveable { mutableStateOf(false) }
    var editing by rememberSaveable { mutableStateOf<String?>(null) }
    val list = rememberLazyListState()
    var hasAdded by remember { mutableStateOf(false) }
    LaunchedEffect(bridges) {
        if (hasAdded) {
            hasAdded = false // First, because a touch ends the scrolling.
            list.animateScrollToItem(if (showsProblems) inputIndex(bridges.size) else 0)
        }
    }
    val chosen = remember(settings) { settings.chosenBridgeLine() }
    val switch = rememberSwitch(connection, needsReconnect, actions, settings, onChange)
    val focus = LocalFocusManager.current

    /** What cannot be used stays in the field, so that it can be corrected there. */
    fun add(text: String) {
        val added = settings.withAddedBridges(text).ownBridgeLines().size - bridges.size
        onChange { it.withAddedBridges(text) }
        val rejected = rejectedLines(text)
        draft = rejected.joinToString("\n") { it.text }
        showsProblems = rejected.isNotEmpty()
        hasAdded = added > 0
        if (rejected.isEmpty()) focus.clearFocus() // The list needs the space of the keyboard.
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

    fun delete(deleted: List<BridgeLine>, message: String) {
        val before = settings
        onChange { it.withoutBridges(deleted) }
        scope.launch {
            val answer = snackbar.showSnackbar(message, resources.getString(R.string.own_bridges_undo))
            if (answer == SnackbarResult.ActionPerformed) {
                onChange { it.withRestoredBridges(before, deleted) }
            }
        }
    }

    fun deleteSilent() =
        delete(silent, resources.getQuantityString(R.plurals.own_bridges_deleted_count, silent.size, silent.size))

    ScreenFrame(
        title = stringResource(R.string.own_bridges_title),
        onBack = onBack,
        snackbar = snackbar,
        notice = when {
            needsReconnect && !switch.isPending -> ({ ReconnectOffer(actions::reconnect) })
            // The very first time Home has something to explain before it connects.
            settings.firstRunDone && settings.bridgeChoice == BridgeChoice.OWN ->
                ({ ConnectionBar(connection, lockdown, settings, actions::connect, actions::disconnect) })
            else -> null
        },
    ) { padding ->
        OwnBridgeList(
            bridges = bridges,
            areUsed = settings.bridgeChoice == BridgeChoice.OWN,
            onUse = { use -> onChange { it.copy(useOwnBridges = use) } },
            chosen = chosen,
            onChoose = switch.choose,
            checks = checks,
            onEdit = { editing = it.raw },
            padding = padding,
            state = list,
            check = { OwnBridgeCheck(scan, silent.size, onCheck = { onCheck(bridges, it) }, onStop, ::deleteSilent) },
        ) {
            BridgeField(draft, { draft = it }, if (showsProblems) rejectedLines(draft) else emptyList())
            FlowRow(
                Modifier.padding(top = Spacing.s, bottom = Spacing.l),
                horizontalArrangement = Arrangement.spacedBy(Spacing.s),
            ) {
                QuietButton(stringResource(R.string.own_bridges_paste), ::paste)
                QuietButton(stringResource(R.string.own_bridges_add), { add(draft) }, enabled = draft.isNotBlank())
            }
            MoreBridges(onScan = { onOpen(Destination.SCAN) }, onTelegram = ::askOnTelegram)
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
            delete(listOf(edited), resources.getString(R.string.own_bridges_deleted))
            editing = null
        },
        onDismiss = { editing = null },
    )
}

/** [choose] picks one bridge, or with null all of them. Meanwhile it [isPending] that the connection switches to it. */
private class Switch(val isPending: Boolean, val choose: (BridgeLine?) -> Unit)

/** A connection that does not work yet switches at once to what the user picks. */
@Composable
private fun rememberSwitch(
    connection: ConnectionState,
    needsReconnect: Boolean,
    actions: ConnectionActions,
    settings: Settings,
    onChange: ChangeSettings,
): Switch {
    var isPending by rememberSaveable { mutableStateOf(false) }
    var wanted by rememberSaveable { mutableStateOf<String?>(null) }
    LaunchedEffect(isPending, wanted, settings, connection, needsReconnect) {
        // Only once the choice is in the settings, because the connection reads it from there.
        if (!isPending || settings.chosenBridge != wanted || !settings.useOwnBridges) return@LaunchedEffect
        when (bridgeSwitch(connection, needsReconnect)) {
            BridgeSwitch.WAIT -> return@LaunchedEffect
            BridgeSwitch.RECONNECT -> actions.reconnect()
            BridgeSwitch.CONNECT -> actions.connect()
            BridgeSwitch.LEAVE -> Unit
        }
        isPending = false
    }
    return Switch(isPending) { bridge ->
        onChange { it.withChosenBridge(bridge) }
        wanted = bridge?.raw
        isPending = true
    }
}

private fun Resources.addedMessage(count: Int): String =
    if (count == 0) getString(R.string.own_bridges_known) else getQuantityString(R.plurals.own_bridges_added, count, count)
