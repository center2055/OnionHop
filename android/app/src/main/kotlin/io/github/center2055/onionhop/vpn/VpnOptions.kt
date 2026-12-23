package io.github.center2055.onionhop.vpn

import io.github.center2055.onionhop.AppScope

/** The user's settings that the connection depends on. */
data class VpnOptions(
    val apps: AppRule = AppRule.All,
    /** Printers and other devices in the home network stay reachable. */
    val allowLan: Boolean = false,
    /** The tunnel opens before Tor is ready, so that nothing leaves the phone meanwhile. */
    val blockWhileConnecting: Boolean = false,
    /** Two lowercase letters, or null for any country. */
    val exitCountry: String? = null,
    /** Of the apps in [AppRule.Only]. An app that is installed again gets a new one, and the tunnel must follow. */
    val uids: Set<Int> = emptySet(),
)

internal fun VpnOptions.withUids(uidOf: (packageName: String) -> Int?): VpnOptions =
    if (apps is AppRule.Only) copy(uids = apps.packages.mapNotNull(uidOf).toSet()) else this

/** Which apps go through Tor, by package name. */
sealed interface AppRule {
    data object All : AppRule
    data class Only(val packages: Set<String>) : AppRule
    data class Except(val packages: Set<String>) : AppRule
}

fun AppRule.toScope(): AppScope = when (this) {
    AppRule.All -> AppScope.All
    is AppRule.Only -> AppScope.Only(packages.size)
    is AppRule.Except -> AppScope.Except(packages.size)
}
