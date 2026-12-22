package io.github.center2055.onionhop.vpn

import android.content.Context
import androidx.core.content.edit

/** Whether the user wants to be connected. Outlives the process, so that a restart can pick up where it was. */
interface ConnectionMemory {
    var wanted: Boolean
}

class VpnMemory(context: Context) : ConnectionMemory {
    private val preferences = context.getSharedPreferences("vpn", Context.MODE_PRIVATE)

    override var wanted: Boolean
        get() = preferences.getBoolean(WANTED, false)
        set(value) = preferences.edit { putBoolean(WANTED, value) }

    var tunnelEpoch: Int
        get() = preferences.getInt(EPOCH, 0)
        set(value) = preferences.edit { putInt(EPOCH, value) }

    private companion object {
        const val WANTED = "wanted"
        const val EPOCH = "tunnel_epoch"
    }
}
