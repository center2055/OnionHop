package io.github.center2055.onionhop.vpn

/**
 * The first number of the made-up addresses that stand for host names. It moves at every engine start, so an address
 * an app still remembers from before can never mean a different site.
 */
internal object HevEpoch {
    private const val FIRST = 241
    private const val LAST = 254

    fun after(previous: Int): Int = if (previous in FIRST until LAST) previous + 1 else FIRST
}

/** No user name: Tor would then separate the tunnel from the app's own requests, and the exit shown would be wrong. */
internal fun hevConfig(socksPort: Int, epoch: Int): String =
    """
    tunnel:
      mtu: ${TunnelAddresses.MTU}
      icmp: 'off'
    socks5:
      address: 127.0.0.1
      port: $socksPort
      udp: 'reject'
    mapdns:
      address: ${TunnelAddresses.DNS}
      port: 53
      network: $epoch.0.0.0
      netmask: 255.0.0.0
      cache-size: 10000
    misc:
      connect-timeout: 5000
      tcp-read-write-timeout: 3600000
      max-session-count: 1024
      log-level: error
    """.trimIndent() + "\n"
