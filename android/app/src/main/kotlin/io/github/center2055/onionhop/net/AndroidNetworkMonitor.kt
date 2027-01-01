package io.github.center2055.onionhop.net

import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.Process
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** Create one per process; it listens for as long as the process lives. Our own VPN is the one with [vpnAddress]. */
class AndroidNetworkMonitor(context: Context, private val vpnAddress: String) : NetworkMonitor, AppNames {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private val _status = MutableStateFlow<NetworkStatus>(NetworkStatus.Offline)
    override val status: StateFlow<NetworkStatus> = _status.asStateFlow()

    /** Not a part of [status], because a change is no reason to connect again. */
    private val _hasFixedServer = MutableStateFlow(false)
    override val hasFixedServer: StateFlow<Boolean> = _hasFixedServer.asStateFlow()

    private val best = BestNetwork()

    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            val capabilities = connectivity.getNetworkCapabilities(network)
            val captivePortal = capabilities?.hasCapability(NetworkCapabilities.NET_CAPABILITY_CAPTIVE_PORTAL) == true
            _status.value = best.available(network.networkHandle, captivePortal)
            fixedServer(connectivity.getLinkProperties(network))
        }

        override fun onCapabilitiesChanged(network: Network, capabilities: NetworkCapabilities) {
            best.changed(
                id = network.networkHandle,
                captivePortal = capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_CAPTIVE_PORTAL),
            )?.let { _status.value = it }
        }

        override fun onLinkPropertiesChanged(network: Network, link: LinkProperties) {
            if (best.isCurrent(network.networkHandle)) fixedServer(link)
        }

        override fun onLost(network: Network) {
            best.lost(network.networkHandle)?.let { _status.value = it }
        }
    }

    init {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            // A plain request already asks for internet access and leaves VPNs out.
            val request = NetworkRequest.Builder().addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET).build()
            connectivity.registerBestMatchingNetworkCallback(request, callback, Handler(Looper.getMainLooper()))
        } else {
            // Our own VPN never shows up here, because this app is excluded from it.
            connectivity.registerDefaultNetworkCallback(callback)
        }
    }

    /**
     * Whether Android runs a VPN at all. Network callbacks cannot tell: they leave out a VPN that does not apply to
     * the asking app, and ours never applies to us.
     */
    @Suppress("DEPRECATION")
    fun hasVpn(): Boolean = connectivity.allNetworks.any {
        connectivity.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true
    }

    override fun work(): Boolean = ownVpns().let { it.isNotEmpty() && it.all(::isValidated) }

    // Android ignores a report that says what it believes already.
    override fun recheck() = ownVpns().forEach { connectivity.reportNetworkConnectivity(it, !isValidated(it)) }

    /** Two for a moment while one replaces the other. A work profile can have the VPN of another app. */
    @Suppress("DEPRECATION")
    private fun ownVpns(): List<Network> = connectivity.allNetworks.filter { network ->
        val addresses = connectivity.getLinkProperties(network)?.linkAddresses.orEmpty()
        addresses.any { it.address.hostAddress == vpnAddress } && isOwn(network)
    }

    /** The address alone would also fit a second OnionHop in a work profile. Before Android 11 nobody tells. */
    private fun isOwn(network: Network): Boolean = Build.VERSION.SDK_INT < Build.VERSION_CODES.R ||
        connectivity.getNetworkCapabilities(network)?.ownerUid == Process.myUid()

    private fun fixedServer(link: LinkProperties?) {
        // With the setting "Automatic" there is no name. Android 9 has the setting, but does not use it for VPNs.
        _hasFixedServer.value = link != null && Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q &&
            link.isPrivateDnsActive && link.privateDnsServerName != null
    }

    /** With a fixed server Android calls a VPN validated only after it has found a name through that server. */
    private fun isValidated(network: Network): Boolean =
        connectivity.getNetworkCapabilities(network)
            ?.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED) == true
}
