package io.github.center2055.onionhop.settings

import io.github.center2055.onionhop.connect.ConnectChoices
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.vpn.AppRule
import io.github.center2055.onionhop.vpn.VpnOptions

/** Everything the user can choose. The defaults are what a new user gets. */
data class Settings(
    /** Where the user is, as two lowercase letters. Null: found out by the app. */
    val country: String? = null,
    /** The way into Tor. Null: Smart Connect decides. */
    val transport: Transport? = null,
    /** Goes before [transport], which stays as it is for later. */
    val useOwnBridges: Boolean = false,
    /** As the user typed them, one per line. Use [ownBridgeLines] to get the valid ones. */
    val ownBridges: String = "",
    /** Two lowercase letters, or null for any country. */
    val exitCountry: String? = null,
    val apps: AppRule = AppRule.All,
    val allowLan: Boolean = false,
    val blockWhileConnecting: Boolean = false,
    val theme: ThemeSetting = ThemeSetting.SYSTEM,
    val dynamicColour: Boolean = false,
    val firstRunDone: Boolean = false,
)

enum class ThemeSetting { SYSTEM, LIGHT, DARK }

/** How a screen changes settings: `onChange { it.copy(allowLan = true) }`. */
typealias ChangeSettings = ((Settings) -> Settings) -> Unit

fun Settings.ownBridgeLines(): List<BridgeLine> = readBridgeList(ownBridges)

fun Settings.connectChoices() = ConnectChoices(
    country = country,
    transport = transport,
    ownBridges = if (useOwnBridges) ownBridgeLines() else emptyList(),
)

fun Settings.vpnOptions() = VpnOptions(
    // Android cannot open a VPN for no app at all. Until one is chosen, all apps go through Tor.
    apps = if ((apps as? AppRule.Only)?.packages?.isEmpty() == true) AppRule.All else apps,
    allowLan = allowLan,
    blockWhileConnecting = blockWhileConnecting,
    exitCountry = exitCountry,
)
