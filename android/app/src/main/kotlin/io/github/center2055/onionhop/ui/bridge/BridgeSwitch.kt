package io.github.center2055.onionhop.ui.bridge

import io.github.center2055.onionhop.ConnectionState

/** What to do about a connection after the user has picked another of their bridges. */
internal enum class BridgeSwitch {
    /** It is not clear yet which bridge the connection uses. */
    WAIT,

    /** Nothing works yet, so there is nothing to lose. */
    RECONNECT,

    /** A connection that works is only ended when the user says so, and without one the next reads the settings anyway. */
    LEAVE,
}

/** [needsReconnect]: the connection uses another bridge than the user has picked. */
internal fun bridgeSwitch(connection: ConnectionState, needsReconnect: Boolean): BridgeSwitch = when (connection) {
    is ConnectionState.Preparing -> BridgeSwitch.WAIT
    is ConnectionState.Connecting, is ConnectionState.Checking, is ConnectionState.Reconnecting ->
        if (needsReconnect) BridgeSwitch.RECONNECT else BridgeSwitch.LEAVE
    is ConnectionState.Connected, is ConnectionState.NoInternet, is ConnectionState.Failed,
    ConnectionState.Off, ConnectionState.NeedsPermission, ConnectionState.Disconnecting,
    -> BridgeSwitch.LEAVE
}
