package io.github.center2055.onionhop.net

/**
 * Follows the callback that reports Android's best network. Callbacks arrive one after another on one thread, so this
 * needs no locking. Only the network that is current may change the status: a late callback of the network that was
 * just replaced must not hide the new one.
 */
internal class BestNetwork {
    private var current: Long? = null

    /** A network has become the best one. */
    fun available(id: Long, captivePortal: Boolean): NetworkStatus {
        current = id
        return NetworkStatus.Online(id, captivePortal)
    }

    /** Capabilities changed. Returns the new status only for the current network. */
    fun changed(id: Long, captivePortal: Boolean): NetworkStatus? =
        if (id == current) NetworkStatus.Online(id, captivePortal) else null

    /** Returns Offline only when the current network was lost, not when an older one goes away. */
    fun lost(id: Long): NetworkStatus? =
        if (id != current) {
            null
        } else {
            current = null
            NetworkStatus.Offline
        }

    fun isCurrent(id: Long): Boolean = id == current
}
