package io.github.center2055.onionhop.settings

import android.content.pm.PackageManager
import io.github.center2055.onionhop.connect.ConnectChoices
import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.core.tor.TorrcWriter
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
    /** One per line. Use [ownBridgeLines] to read them. */
    val ownBridges: String = "",
    /** The lines of the own bridges to use. Empty: all of them. Use [chosenBridgeLines] to read them. */
    val chosenBridges: Set<String> = emptySet(),
    /** Two lowercase letters, or null for any country. */
    val exitCountry: String? = null,
    /** Whether a connection captures apps in a VPN, runs the local proxy, or both. */
    val mode: ConnectionMode = ConnectionMode.VPN,
    val apps: AppRule = AppRule.All,
    /** What [apps] had when it last was [AppRule.Only], so that trying another rule loses nothing. */
    val lastOnlyApps: Set<String> = emptySet(),
    /** The same for [AppRule.Except]. */
    val lastExceptApps: Set<String> = emptySet(),
    val allowLan: Boolean = false,
    /**
     * Whether the proxy listeners accept connections from the local network instead of only this phone.
     *
     * This is deliberately separate from [allowLan]: reachable printers should not silently turn the phone into a
     * Tor proxy for every device on the network. See [ConnectionMode.usesProxy].
     */
    val allowLanProxy: Boolean = false,
    /** Local SOCKS5 port for apps and devices that use the proxy. */
    val proxySocksPort: Int = TorrcWriter.PROXY_SOCKS_PORT,
    /** Local HTTP CONNECT port for apps and devices that use the proxy. */
    val proxyHttpPort: Int = TorrcWriter.PROXY_HTTP_PORT,
    val blockWhileConnecting: Boolean = false,
    val theme: ThemeSetting = ThemeSetting.SYSTEM,
    val dynamicColour: Boolean = false,
    /** Before the app shows anything. See [io.github.center2055.onionhop.look.AppLock]. */
    val askForScreenLock: Boolean = false,
    val firstRunDone: Boolean = false,
    /** The user has answered whether to add the tile to the Quick Settings. */
    val tileOffered: Boolean = false,
    /** The version code of a newer app that the user does not want to hear of on Home any more. */
    val hiddenVersion: Int? = null,
)

enum class ThemeSetting { SYSTEM, LIGHT, DARK }

/**
 * What a connection does with the VPN interface and the public proxy listeners.
 *
 * [VPN] is the upstream behaviour: apps are captured by the TUN, and no public SOCKS/HTTP listener is opened.
 * [PROXY] runs Tor without a TUN and opens the configured SOCKS5 and HTTP CONNECT listeners (9050 and 9080 by
 * default), so only apps that speak a proxy can use Tor. [VPN_AND_PROXY] writes both. Android's always-on VPN or lockdown still
 * forces a TUN in [PROXY], which effectively turns that connection into [VPN_AND_PROXY] for its lifetime.
 */
enum class ConnectionMode {
    VPN, PROXY, VPN_AND_PROXY;

    /** Whether a TUN is created. */
    val usesVpn: Boolean get() = this != PROXY

    /** Whether the public SOCKS5/HTTP listeners are opened. */
    val usesProxy: Boolean get() = this != VPN
}

/** How a screen changes settings: `onChange { it.copy(allowLan = true) }`. */
typealias ChangeSettings = ((Settings) -> Settings) -> Unit

fun Settings.ownBridgeLines(): List<BridgeLine> = readBridgeList(ownBridges)

/** Those that the user has picked out of several own bridges. Empty if none is, because then all of them are used. */
fun Settings.chosenBridgeLines(): List<BridgeLine> =
    if (chosenBridges.isEmpty()) emptyList()
    else ownBridgeLines().takeIf { it.size > 1 }.orEmpty().filter { it.raw in chosenBridges }

/** Whether there are own bridges that the user could still try, because only some of them are picked. */
fun Settings.leavesOutOwnBridges(): Boolean = chosenBridgeLines().size in 1 until ownBridgeLines().size

fun Settings.connectChoices() = ConnectChoices(
    transport = transport,
    ownBridges = if (useOwnBridges) chosenBridgeLines().ifEmpty { ownBridgeLines() } else emptyList(),
)

fun Settings.vpnOptions(isInstalled: (packageName: String) -> Boolean) = VpnOptions(
    mode = mode,
    apps = apps.withoutMissing(isInstalled),
    allowLan = allowLan,
    blockWhileConnecting = blockWhileConnecting,
    exitCountry = exitCountry,
    allowLanProxy = allowLanProxy,
    proxySocksPort = proxySocksPort,
    proxyHttpPort = proxyHttpPort,
)

/** Whether both ports are usable public proxy ports and different from each other. */
fun proxyPortsValid(socksPort: Int, httpPort: Int): Boolean = socksPort in TorrcWriter.PROXY_PORT_MIN..TorrcWriter.PROXY_PORT_MAX &&
    httpPort in TorrcWriter.PROXY_PORT_MIN..TorrcWriter.PROXY_PORT_MAX && socksPort != httpPort

internal fun PackageManager.isInstalled(packageName: String): Boolean = try {
    getApplicationInfo(packageName, 0)
    true
} catch (_: PackageManager.NameNotFoundException) {
    false
}

/** Android cannot open a VPN for no app at all. So with none to choose from, all apps go through Tor. */
private fun AppRule.withoutMissing(isInstalled: (String) -> Boolean): AppRule {
    val rest = when (this) {
        AppRule.All -> AppRule.All
        is AppRule.Only -> AppRule.Only(packages.filter(isInstalled).toSet())
        is AppRule.Except -> AppRule.Except(packages.filter(isInstalled).toSet())
    }
    return if (rest == AppRule.Only(emptySet()) || rest == AppRule.Except(emptySet())) AppRule.All else rest
}
