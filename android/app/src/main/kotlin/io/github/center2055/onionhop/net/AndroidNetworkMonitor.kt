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
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** Create one per process; it listens for as long as the process lives. */
class AndroidNetworkMonitor(context: Context) : NetworkMonitor {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private val _status = MutableStateFlow<NetworkStatus>(NetworkStatus.Offline)
    override val status: StateFlow<NetworkStatus> = _status.asStateFlow()

    private val _hasFixedPrivateDns = MutableStateFlow(false)

    /**
     * Whether "Private DNS" in Android's settings is set to a server that the user has typed in. Android then also asks
     * that server for the apps in our VPN. Not a part of [status], because a change is no reason to connect again.
     */
    val hasFixedPrivateDns: StateFlow<Boolean> = _hasFixedPrivateDns.asStateFlow()

    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onCapabilitiesChanged(network: Network, capabilities: NetworkCapabilities) {
            _status.value = NetworkStatus.Online(
                id = network.networkHandle,
                captivePortal = capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_CAPTIVE_PORTAL),
            )
        }

        override fun onLinkPropertiesChanged(network: Network, link: LinkProperties) {
            // With the setting "Automatic" there is no name.
            _hasFixedPrivateDns.value = Build.VERSION.SDK_INT >= Build.VERSION_CODES.P &&
                link.isPrivateDnsActive && link.privateDnsServerName != null
        }

        override fun onLost(network: Network) {
            _status.value = NetworkStatus.Offline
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
}
