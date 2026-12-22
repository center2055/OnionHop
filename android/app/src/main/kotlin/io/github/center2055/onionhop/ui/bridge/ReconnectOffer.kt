package io.github.center2055.onionhop.ui.bridge

import androidx.compose.material3.SnackbarDuration
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.SnackbarResult
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.res.stringResource
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.ConnectChoices

/**
 * A connection keeps the bridge it was started with. If [choices] change while there is one, this offers to start
 * over, and takes the offer back if the user returns to the old choice.
 */
@Composable
internal fun ReconnectOffer(
    connection: ConnectionState,
    choices: ConnectChoices,
    snackbar: SnackbarHostState,
    onReconnect: () -> Unit,
) {
    val message = stringResource(R.string.bridge_reconnect)
    val action = stringResource(R.string.bridge_reconnect_action)
    val isRunning = connection.isRunning
    var inUse by remember { mutableStateOf(choices) }
    LaunchedEffect(choices, isRunning) {
        if (!isRunning) inUse = choices
        if (choices == inUse) return@LaunchedEffect
        val answer = snackbar.showSnackbar(message, action, duration = SnackbarDuration.Long)
        if (answer == SnackbarResult.ActionPerformed) {
            inUse = choices
            onReconnect()
        }
    }
}

/** Whether `reconnect()` would do something. */
internal val ConnectionState.isRunning: Boolean
    get() = when (this) {
        ConnectionState.Off, ConnectionState.NeedsPermission, ConnectionState.Disconnecting, is ConnectionState.Failed -> false
        is ConnectionState.Preparing, is ConnectionState.Connecting, is ConnectionState.Checking,
        is ConnectionState.Connected, is ConnectionState.Reconnecting, is ConnectionState.NoInternet,
        -> true
    }
