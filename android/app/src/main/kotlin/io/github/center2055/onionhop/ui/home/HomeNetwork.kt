package io.github.center2055.onionhop.ui.home

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import androidx.compose.runtime.Composable
import androidx.compose.runtime.produceState
import androidx.compose.runtime.State
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import java.net.Inet4Address
import kotlinx.coroutines.delay

/**
 * The IPv4 address of the phone in the local network, or null if it has no Wi-Fi/Ethernet address.
 *
 * Only transports that connect this phone to other local devices are used. Mobile data is deliberately left out:
 * its address is not reachable from the local network, and the proxy's 0.0.0.0 listener must not be advertised with
 * it. No additional permission is needed for the active networks.
 */
internal fun lanIpv4(context: Context): String? {
    val connectivity = context.getSystemService(ConnectivityManager::class.java) ?: return null
    @Suppress("DEPRECATION")
    val networks = (listOfNotNull(connectivity.activeNetwork) + connectivity.allNetworks).distinct()
    return networks.firstNotNullOfOrNull { network ->
        val capabilities = connectivity.getNetworkCapabilities(network)
        if (capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) != true &&
            capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) != true
        ) {
            return@firstNotNullOfOrNull null
        }
        ipv4Of(connectivity, network)
    }
}

private fun ipv4Of(connectivity: ConnectivityManager, network: Network): String? =
    connectivity.getLinkProperties(network)?.linkAddresses
        ?.map { it.address }
        ?.filterIsInstance<Inet4Address>()
        ?.firstOrNull { !it.isLoopbackAddress && !it.isLinkLocalAddress }
        ?.hostAddress

/** Polls the local address while the screen is visible, because Wi-Fi can change without a new connection. */
@Composable
internal fun rememberLanIpv4(enabled: Boolean): State<String?> {
    val context = LocalContext.current
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    return produceState<String?>(initialValue = null, enabled) {
        if (!enabled) {
            value = null
            return@produceState
        }
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) {
                value = lanIpv4(context.applicationContext)
                delay(LAN_REFRESH_MILLIS)
            }
        }
    }
}

private const val LAN_REFRESH_MILLIS = 5_000L
