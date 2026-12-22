package io.github.center2055.onionhop.vpn

import android.content.Context
import androidx.core.content.edit

/** Outlives the process, so that a new one can pick up where it was. */
interface ConnectionMemory {
    /** The start of the phone during which the user last wanted to be connected. Null after disconnecting. */
    var wantedInBoot: Int?
}

class VpnMemory(context: Context) : ConnectionMemory {
    private val preferences = context.getSharedPreferences("vpn", Context.MODE_PRIVATE)

    override var wantedInBoot: Int?
        get() = if (WANTED in preferences) preferences.getInt(WANTED, 0) else null
        set(value) = preferences.edit { if (value == null) remove(WANTED) else putInt(WANTED, value) }

    var tunnelEpoch: Int
        get() = preferences.getInt(EPOCH, 0)
        set(value) = preferences.edit { putInt(EPOCH, value) }

    private companion object {
        const val WANTED = "wanted_in_boot"
        const val EPOCH = "tunnel_epoch"
    }
}
