package io.github.center2055.onionhop.connect

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.telephony.TelephonyManager
import io.github.center2055.onionhop.core.smart.CountrySignals
import java.net.Inet4Address
import java.util.TimeZone

/** What the phone itself knows about where it is. Needs no permission and asks nobody. */
internal interface Phone {
    fun countrySignals(setting: String?, remembered: String?): CountrySignals

    /**
     * Tells networks apart, so that Smart Connect remembers what works on each. Two Wi-Fi networks can share a key;
     * that only changes the order of the attempts.
     */
    fun networkKey(country: String?): String
}

internal class AndroidPhone(context: Context) : Phone {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private val telephony = context.getSystemService(TelephonyManager::class.java)

    override fun countrySignals(setting: String?, remembered: String?) = CountrySignals(
        setting = setting,
        network = telephony?.networkCountryIso,
        sim = telephony?.simCountryIso,
        onRoamingMobileData = isOnMobileData() && telephony?.isNetworkRoaming == true,
        remembered = remembered,
        timeZoneId = TimeZone.getDefault().id,
    )

    override fun networkKey(country: String?): String {
        val network = if (isOnMobileData()) "m:${telephony?.networkOperator}" else gateway()?.let { "gw:$it" }
        return "${country ?: "??"}/${network ?: "?"}"
    }

    // This app is outside its own VPN, so the active network is the phone's real one.
    private fun isOnMobileData(): Boolean = connectivity.getNetworkCapabilities(connectivity.activeNetwork)
        ?.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) == true

    private fun gateway(): String? = connectivity.getLinkProperties(connectivity.activeNetwork)?.routes
        ?.firstOrNull { it.isDefaultRoute && it.gateway is Inet4Address }
        ?.gateway?.hostAddress
}
