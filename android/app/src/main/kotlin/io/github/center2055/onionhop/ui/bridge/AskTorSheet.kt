package io.github.center2055.onionhop.ui.bridge

import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.BridgeAnswer
import io.github.center2055.onionhop.ui.components.MainButton
import io.github.center2055.onionhop.ui.components.SheetFrame
import io.github.center2055.onionhop.ui.home.openClockSettings

/**
 * Asks Tor for bridges as soon as it opens; closing it stops that. The app keeps what it gets for the next connect.
 * [onConnect] is null where the user did not come to connect.
 */
@Composable
internal fun AskTorSheet(ask: suspend () -> BridgeAnswer, onConnect: (() -> Unit)?, onDismiss: () -> Unit) {
    var round by remember { mutableIntStateOf(0) }
    var answer by remember(round) { mutableStateOf<BridgeAnswer?>(null) }
    LaunchedEffect(round) { answer = ask() }
    SheetFrame(stringResource(R.string.bridge_ask_title), onDismiss) {
        when (val received = answer) {
            null -> {
                Answer(stringResource(R.string.bridge_ask_waiting))
                CircularProgressIndicator(Modifier.align(Alignment.CenterHorizontally))
            }
            BridgeAnswer.Unreachable -> {
                Answer(stringResource(R.string.bridge_ask_unreachable))
                MainButton(stringResource(R.string.bridge_ask_again), { round++ })
            }
            is BridgeAnswer.Received -> Received(received, onConnect, onDismiss)
        }
    }
}

@Composable
private fun Received(answer: BridgeAnswer.Received, onConnect: (() -> Unit)?, onDismiss: () -> Unit) {
    val count = answer.lines.size
    val context = LocalContext.current
    when {
        answer.clockIsWrong -> {
            Answer(stringResource(R.string.bridge_ask_clock))
            MainButton(stringResource(R.string.bridge_ask_set_clock), context::openClockSettings)
        }
        count > 0 && onConnect != null -> {
            Answer(pluralStringResource(R.plurals.bridge_ask_received, count, count))
            MainButton(stringResource(R.string.bridge_ask_connect), onConnect)
        }
        else -> {
            Answer(
                if (count > 0) pluralStringResource(R.plurals.bridge_ask_received, count, count)
                else stringResource(R.string.bridge_ask_none),
            )
            MainButton(stringResource(R.string.bridge_ask_done), onDismiss)
        }
    }
}

@Composable
private fun Answer(text: String) =
    Text(text, Modifier.semantics { liveRegion = LiveRegionMode.Polite }, style = MaterialTheme.typography.bodyMedium)
