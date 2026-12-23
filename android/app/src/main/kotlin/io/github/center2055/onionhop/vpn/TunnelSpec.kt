package io.github.center2055.onionhop.vpn

/**
 * What the VPN interface is built from. Two equal specs need no new interface. Android reads the names in [apps] only
 * once and then goes by the [uids] behind them.
 */
data class TunnelSpec(val apps: AppFilter, val lanBypass: Boolean, val uids: Set<Int>)

/** Android accepts either allowed or excluded apps for one interface, never both. */
sealed interface AppFilter {
    data class Allow(val packages: Set<String>) : AppFilter
    data class Exclude(val packages: Set<String>) : AppFilter
}

/** These bring their own Tor. Sending them through ours would run Tor inside Tor. */
val APPS_WITH_OWN_TOR = setOf(
    "org.torproject.torbrowser",
    "org.torproject.torbrowser_alpha",
    "org.torproject.android",
    "org.torproject.vpn",
    "org.onionshare.android",
    "org.onionshare.android.fdroid",
    "org.briarproject.briar.android",
    "im.cwtch.flwtch",
)

/**
 * [ownPackage] always stays outside, because Tor runs under our user id and would otherwise loop into the tunnel.
 * Under [lockdown] Android cuts excluded apps off completely, so apps with their own Tor then go through the tunnel.
 */
fun tunnelSpec(options: VpnOptions, ownPackage: String, lockdown: Boolean): TunnelSpec {
    val outside = if (lockdown) setOf(ownPackage) else APPS_WITH_OWN_TOR + ownPackage
    val apps = when (val rule = options.apps) {
        AppRule.All -> AppFilter.Exclude(outside)
        is AppRule.Except -> AppFilter.Exclude(rule.packages + outside)
        is AppRule.Only -> AppFilter.Allow(rule.packages - outside)
    }
    return TunnelSpec(apps, options.allowLan, options.uids)
}

object TunnelAddresses {
    const val MTU = 8500
    const val INTERFACE = "198.18.0.1"

    /** Answered inside the tunnel library; no DNS question leaves the phone. */
    const val DNS = "198.18.0.2"

    /** Fixed on purpose: a hostile Wi-Fi could claim that public addresses are local. */
    val LOCAL_NETWORKS = parseRoutes("10.0.0.0/8 172.16.0.0/12 192.168.0.0/16 169.254.0.0/16 224.0.0.0/4")

    /** Everything except [LOCAL_NETWORKS], for Android versions that cannot exclude routes (before 13). */
    val ALL_BUT_LOCAL_NETWORKS = parseRoutes(
        "0.0.0.0/5 8.0.0.0/7 11.0.0.0/8 12.0.0.0/6 16.0.0.0/4 32.0.0.0/3 64.0.0.0/2 128.0.0.0/3 " +
            "160.0.0.0/5 168.0.0.0/8 169.0.0.0/9 169.128.0.0/10 169.192.0.0/11 169.224.0.0/12 " +
            "169.240.0.0/13 169.248.0.0/14 169.252.0.0/15 169.255.0.0/16 170.0.0.0/7 172.0.0.0/12 " +
            "172.32.0.0/11 172.64.0.0/10 172.128.0.0/9 173.0.0.0/8 174.0.0.0/7 176.0.0.0/4 192.0.0.0/9 " +
            "192.128.0.0/11 192.160.0.0/13 192.169.0.0/16 192.170.0.0/15 192.172.0.0/14 192.176.0.0/12 " +
            "192.192.0.0/10 193.0.0.0/8 194.0.0.0/7 196.0.0.0/6 200.0.0.0/5 208.0.0.0/4 240.0.0.0/4",
    )

    private fun parseRoutes(text: String) = text.split(' ').map { route ->
        Route(route.substringBefore('/'), route.substringAfter('/').toInt())
    }
}

data class Route(val address: String, val prefix: Int)
