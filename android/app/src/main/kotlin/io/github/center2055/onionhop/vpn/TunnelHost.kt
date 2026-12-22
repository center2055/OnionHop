package io.github.center2055.onionhop.vpn

/** The running VPN service, as the connection sees it. */
interface TunnelHost {
    val ownPackage: String
    val systemVpn: SystemVpn

    /** Opens a new VPN interface. An earlier one keeps working until it is closed. */
    fun establish(spec: TunnelSpec): Established

    /** Nothing is left to do for the start [startId]: stop, unless there has been another start since. */
    fun release(startId: Int)
}

/** What the user has set in Android's own VPN settings. Unknown before Android 10. */
data class SystemVpn(val alwaysOn: Boolean = false, val lockdown: Boolean = false)

sealed interface Established {
    class Open(val tun: Tun) : Established

    /** The user withdrew the permission or another VPN app is in charge. */
    data object NoPermission : Established

    /** None of the chosen apps is installed. An interface without any would catch all apps, including this one. */
    data object NoApps : Established
}

/** An open VPN interface. Closing it gives the phone its normal connection back. */
interface Tun : AutoCloseable {
    val fd: Int
}
