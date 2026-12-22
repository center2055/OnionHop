package io.github.center2055.onionhop.vpn

import android.app.PendingIntent
import android.content.pm.PackageManager
import android.net.IpPrefix
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import java.net.InetAddress

private const val SESSION_NAME = "OnionHop"
private const val HOST_PREFIX = 32

/**
 * IPv6 is left out on purpose: Android then makes it unreachable for the apps in the tunnel. Allowing the family
 * would let it pass around the tunnel.
 */
internal fun VpnService.Builder.establish(spec: TunnelSpec, openApp: PendingIntent?): Established {
    setSession(SESSION_NAME)
    setMtu(TunnelAddresses.MTU)
    addAddress(TunnelAddresses.INTERFACE, HOST_PREFIX)
    addDnsServer(TunnelAddresses.DNS)
    setBlocking(false)
    openApp?.let(::setConfigureIntent)
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) setMetered(false)
    addRoutes(spec.lanBypass)
    if (!addApps(spec.apps)) return Established.NoApps
    val descriptor = establish() ?: return Established.NoPermission
    return Established.Open(DescriptorTun(descriptor))
}

private fun VpnService.Builder.addRoutes(lanBypass: Boolean) {
    when {
        !lanBypass -> addRoute("0.0.0.0", 0)
        Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU -> {
            addRoute("0.0.0.0", 0)
            TunnelAddresses.LOCAL_NETWORKS.forEach {
                excludeRoute(IpPrefix(InetAddress.getByName(it.address), it.prefix))
            }
        }
        else -> TunnelAddresses.ALL_BUT_LOCAL_NETWORKS.forEach { addRoute(it.address, it.prefix) }
    }
}

/** False if the list of allowed apps came out empty. */
private fun VpnService.Builder.addApps(filter: AppFilter): Boolean = when (filter) {
    is AppFilter.Exclude -> {
        filter.packages.forEach { ifInstalled { addDisallowedApplication(it) } }
        true
    }
    is AppFilter.Allow -> filter.packages.count { ifInstalled { addAllowedApplication(it) } } > 0
}

private inline fun ifInstalled(add: () -> Unit): Boolean = try {
    add()
    true
} catch (_: PackageManager.NameNotFoundException) {
    false
}

private class DescriptorTun(private val descriptor: ParcelFileDescriptor) : Tun {
    override val fd: Int get() = descriptor.fd
    override fun close() = descriptor.close()
}
