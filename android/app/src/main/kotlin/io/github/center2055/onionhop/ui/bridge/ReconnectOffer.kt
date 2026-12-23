package io.github.center2055.onionhop.ui.bridge

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.connect.ConnectChoices
import io.github.center2055.onionhop.ui.components.QuietButton
import io.github.center2055.onionhop.ui.theme.Spacing

/**
 * A connection keeps the bridge it was started with. Whether that differs from what the user [wants] by now. [inUse] is
 * what the latest attempt went by.
 */
internal fun ConnectionState.needsReconnect(inUse: ConnectChoices?, wants: ConnectChoices): Boolean = when (this) {
    is ConnectionState.Connecting, is ConnectionState.Checking, is ConnectionState.Connected,
    is ConnectionState.Reconnecting,
    -> inUse != null && inUse != wants
    // Nothing runs, or the next attempt reads the settings anyway.
    ConnectionState.Off, ConnectionState.NeedsPermission, ConnectionState.Disconnecting,
    is ConnectionState.Preparing, is ConnectionState.NoInternet, is ConnectionState.Failed,
    -> false
}

/** Stays until the user reconnects or returns to the old choice: the provider may see Tor until then. */
@Composable
internal fun ReconnectOffer(onReconnect: () -> Unit) = FlowRow(
    horizontalArrangement = Arrangement.spacedBy(Spacing.m),
    itemVerticalAlignment = Alignment.CenterVertically,
) {
    Text(
        stringResource(R.string.bridge_reconnect),
        Modifier.semantics { liveRegion = LiveRegionMode.Polite },
        style = MaterialTheme.typography.bodyMedium,
    )
    QuietButton(stringResource(R.string.bridge_reconnect_action), onReconnect)
}
