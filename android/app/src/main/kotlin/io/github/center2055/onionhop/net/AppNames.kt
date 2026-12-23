package io.github.center2055.onionhop.net

import kotlinx.coroutines.flow.StateFlow

/**
 * Whether the apps in our VPN can look up names while "Private DNS" in Android's settings is set to a server that the
 * user has typed in. Android then asks only that server, and it checks by itself whether the server can be reached.
 */
interface AppNames {
    /** Without such a server the tunnel answers, and the rest of this means nothing. */
    val hasFixedServer: StateFlow<Boolean>

    /** What Android found when it last checked the server through our VPN. */
    fun work(): Boolean

    /** Asks Android to look up the address of the server again and to check it now. */
    fun recheck()
}
