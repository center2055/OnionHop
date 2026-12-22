package io.github.center2055.onionhop

import android.app.Application
import android.util.Log
import io.github.center2055.onionhop.connect.BundledBridges
import io.github.center2055.onionhop.connect.CountryFinder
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

    private val phone by lazy { Phone(this) }
    private val networkMemory by lazy { FileNetworkMemory(File(noBackupFilesDir, "smartconnect.json")) }
    private val countries by lazy { CountryFinder(phone, networkMemory) }

    override val connection: ConnectionController by lazy {
        val networks = AndroidNetworkMonitor(this)
        val connector = SmartConnector(
            engine = ExecTorEngine(this, onLog = ::log),
            phone = phone,
            countries = countries,
            networks = networks,
            memory = networkMemory,
            bundled = { BundledBridges.load(assets) },
            choices = { settings.loaded.first().connectChoices() },
            log = ::log,
        )
        createConnection(this, connector, networks, settings.loaded.map { it.vpnOptions() }.distinctUntilChanged(), ::log)
    }

    val vpn: VpnLauncher by lazy { VpnLauncher(this, connection) }

    /** Where the phone seems to be, as two capital letters. Null if it cannot tell. */
    suspend fun likelyCountry(): String? = countries.find(setting = null)?.code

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

    private fun log(text: String) {
        val line = logBook.add(text)
        if (BuildConfig.DEBUG) Log.i("OnionHop", line.text)
    }
}
