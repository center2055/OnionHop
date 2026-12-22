package io.github.center2055.onionhop

import android.app.Application
import android.content.pm.PackageManager
import android.util.Log
import io.github.center2055.onionhop.connect.BundledBridges
import io.github.center2055.onionhop.connect.FileNetworkMemory
import io.github.center2055.onionhop.connect.Phone
import io.github.center2055.onionhop.connect.SmartConnector
import io.github.center2055.onionhop.engine.ExecTorEngine
import io.github.center2055.onionhop.log.LogBook
import io.github.center2055.onionhop.net.AndroidNetworkMonitor
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.SettingsStore
import io.github.center2055.onionhop.settings.connectChoices
import io.github.center2055.onionhop.settings.settingsStorage
import io.github.center2055.onionhop.settings.vpnOptions
import io.github.center2055.onionhop.vpn.ConnectionController
import io.github.center2055.onionhop.vpn.ConnectionOwner
import io.github.center2055.onionhop.vpn.VpnLauncher
import io.github.center2055.onionhop.vpn.createConnection
import java.io.File
import java.io.IOException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/** Holds what exists once per process. */
class OnionHopApp : Application(), ConnectionOwner {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    val logBook = LogBook()

    val settings: SettingsStore by lazy {
        SettingsStore(settingsStorage(File(noBackupFilesDir, "settings.preferences_pb")), scope)
    }

    override val connection: ConnectionController by lazy {
        val networks = AndroidNetworkMonitor(this)
        val connector = SmartConnector(
            engine = ExecTorEngine(this, onLog = ::log),
            phone = Phone(this),
            networks = networks,
            memory = FileNetworkMemory(File(noBackupFilesDir, "smartconnect.json")),
            bundled = { BundledBridges.load(assets) },
            choices = { settings.loaded.first().connectChoices() },
            log = ::log,
        )
        // Every connection asks anew what is installed, because apps come and go.
        val options = settings.loaded.map { it.vpnOptions(::isInstalled) }.distinctUntilChanged()
        createConnection(this, connector, networks, options, ::log)
    }

    val vpn: VpnLauncher by lazy { VpnLauncher(this, connection) }

    /** For the screens. A connection that starts right after this call already uses the change. */
    fun changeSettings(change: (Settings) -> Settings) {
        scope.launch(start = CoroutineStart.UNDISPATCHED) {
            try {
                settings.update(change)
            } catch (e: IOException) {
                log("The settings could not be saved: ${e.javaClass.simpleName}")
            }
        }
    }

    private fun isInstalled(packageName: String): Boolean = try {
        packageManager.getApplicationInfo(packageName, 0)
        true
    } catch (_: PackageManager.NameNotFoundException) {
        false
    }

    private fun log(text: String) {
        val line = logBook.add(text)
        if (BuildConfig.DEBUG) Log.i("OnionHop", line.text)
    }
}
