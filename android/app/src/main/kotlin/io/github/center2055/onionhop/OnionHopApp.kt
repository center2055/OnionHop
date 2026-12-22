package io.github.center2055.onionhop

import android.app.Application
import android.util.Log
import io.github.center2055.onionhop.connect.BundledBridges
import io.github.center2055.onionhop.connect.ConnectChoices
import io.github.center2055.onionhop.connect.FileNetworkMemory
import io.github.center2055.onionhop.connect.Phone
import io.github.center2055.onionhop.connect.SmartConnector
import io.github.center2055.onionhop.engine.ExecTorEngine
import io.github.center2055.onionhop.net.AndroidNetworkMonitor
import io.github.center2055.onionhop.vpn.ConnectionController
import io.github.center2055.onionhop.vpn.ConnectionOwner
import io.github.center2055.onionhop.vpn.VpnLauncher
import io.github.center2055.onionhop.vpn.VpnOptions
import io.github.center2055.onionhop.vpn.createConnection
import java.io.File
import kotlinx.coroutines.flow.MutableStateFlow

/** Holds what exists once per process. */
class OnionHopApp : Application(), ConnectionOwner {
    val vpnOptions = MutableStateFlow(VpnOptions())
    val connectChoices = MutableStateFlow(ConnectChoices())

    override val connection: ConnectionController by lazy {
        val networks = AndroidNetworkMonitor(this)
        val connector = SmartConnector(
            engine = ExecTorEngine(this, onLog = ::log),
            phone = Phone(this),
            networks = networks,
            memory = FileNetworkMemory(File(noBackupFilesDir, "smartconnect.json")),
            bundled = { BundledBridges.load(assets) },
            choices = { connectChoices.value },
            log = ::log,
        )
        createConnection(this, connector, networks, vpnOptions, ::log)
    }

    val vpn: VpnLauncher by lazy { VpnLauncher(this, connection) }

    /** Lines arrive without addresses, bridges and host names. */
    private fun log(line: String) {
        if (BuildConfig.DEBUG) Log.i("OnionHop", line)
    }
}
