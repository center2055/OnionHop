package io.github.center2055.onionhop.ui.bridge

import androidx.annotation.StringRes
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ownBridgeLines

/** The ways into Tor as people choose them, in the order of the screen. */
enum class BridgeChoice(@StringRes val title: Int, @StringRes internal val hint: Int?, internal val transport: Transport?) {
    AUTOMATIC(R.string.bridge_automatic, R.string.bridge_automatic_hint, null),
    DIRECT(R.string.transport_direct, R.string.bridge_direct_hint, Transport.DIRECT),
    SNOWFLAKE(R.string.transport_snowflake, R.string.bridge_snowflake_hint, Transport.SNOWFLAKE),
    WEBTUNNEL(R.string.transport_webtunnel, R.string.bridge_webtunnel_hint, Transport.WEBTUNNEL),
    OBFS4(R.string.transport_obfs4, R.string.bridge_obfs4_hint, Transport.OBFS4),
    MEEK(R.string.transport_meek, R.string.bridge_meek_hint, Transport.MEEK),
    VANILLA(R.string.transport_vanilla, R.string.bridge_vanilla_hint, Transport.VANILLA),

    /** Its hint says how many there are. */
    OWN(R.string.bridge_own, null, null),
}

/** What a connection really uses: own bridges only count if there are any. */
val Settings.bridgeChoice: BridgeChoice
    get() = when {
        useOwnBridges && ownBridgeLines().isNotEmpty() -> BridgeChoice.OWN
        transport == null -> BridgeChoice.AUTOMATIC
        else -> BridgeChoice.entries.first { it.transport == transport }
    }

internal fun Settings.with(choice: BridgeChoice): Settings =
    if (choice == BridgeChoice.OWN) copy(useOwnBridges = true)
    else copy(useOwnBridges = false, transport = choice.transport)
