package io.github.center2055.onionhop.settings

import android.content.pm.PackageManager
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
    /** One per line. Use [ownBridgeLines] to read them. */
    val ownBridges: String = "",
    /** The lines of the own bridges to use. Empty: all of them. Use [chosenBridgeLines] to read them. */
    val chosenBridges: Set<String> = emptySet(),
    /** Two lowercase letters, or null for any country. */
    val exitCountry: String? = null,
    val apps: AppRule = AppRule.All,
    /** What [apps] had when it last was [AppRule.Only], so that trying another rule loses nothing. */
    val lastOnlyApps: Set<String> = emptySet(),
    /** The same for [AppRule.Except]. */
    val lastExceptApps: Set<String> = emptySet(),
    val allowLan: Boolean = false,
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
    apps = apps.withoutMissing(isInstalled),
    allowLan = allowLan,
    blockWhileConnecting = blockWhileConnecting,
    exitCountry = exitCountry,
)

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
