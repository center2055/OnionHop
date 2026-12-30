package io.github.center2055.onionhop

import android.app.Application
import android.content.res.Configuration
import android.util.Log
import io.github.center2055.onionhop.connect.AndroidPhone
import io.github.center2055.onionhop.connect.BridgeAnswer
import io.github.center2055.onionhop.connect.BridgeRefresher
import io.github.center2055.onionhop.connect.BridgeStore
import io.github.center2055.onionhop.connect.ConnectChoices
import io.github.center2055.onionhop.connect.CountryFinder
import io.github.center2055.onionhop.connect.FileNetworkMemory
import io.github.center2055.onionhop.connect.LastChecks
import io.github.center2055.onionhop.connect.MoatClient
import io.github.center2055.onionhop.connect.ServerCheck
import io.github.center2055.onionhop.connect.SmartConnector
import io.github.center2055.onionhop.connect.SocketServerCheck
import io.github.center2055.onionhop.connect.TextFile
import io.github.center2055.onionhop.connect.UpdateCheck
import io.github.center2055.onionhop.connect.UpdateStatus
import io.github.center2055.onionhop.core.map.Moat
import io.github.center2055.onionhop.core.smart.NetworkMemory
import io.github.center2055.onionhop.core.tor.torVersionNumber
import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.engine.ExecTorEngine
import io.github.center2055.onionhop.engine.LyrebirdTransport
import io.github.center2055.onionhop.engine.TorStartException
import io.github.center2055.onionhop.log.CrashRecord
import io.github.center2055.onionhop.log.LogBook
import io.github.center2055.onionhop.look.AppLook
import io.github.center2055.onionhop.look.appLook
import io.github.center2055.onionhop.look.changeAppLook
import io.github.center2055.onionhop.look.takeOwnIconAway
import io.github.center2055.onionhop.net.AndroidNetworkMonitor
import io.github.center2055.onionhop.net.MeekHttp
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.SettingsStore
import io.github.center2055.onionhop.settings.connectChoices
import io.github.center2055.onionhop.settings.isInstalled
import io.github.center2055.onionhop.settings.settingsStorage
import io.github.center2055.onionhop.settings.vpnOptions
import io.github.center2055.onionhop.vpn.ConnectionController
import io.github.center2055.onionhop.vpn.ConnectionOwner
import io.github.center2055.onionhop.vpn.StatusNotification
import io.github.center2055.onionhop.vpn.TunnelAddresses
import io.github.center2055.onionhop.vpn.VpnLauncher
import io.github.center2055.onionhop.vpn.appInstalls
import io.github.center2055.onionhop.vpn.createConnection
import io.github.center2055.onionhop.vpn.uidOf
import io.github.center2055.onionhop.vpn.withUids
import java.io.File
import java.io.IOException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.channels.BufferOverflow.DROP_OLDEST
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.onStart
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

/** Holds what exists once per process. */
class OnionHopApp : Application(), ConnectionOwner {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    val logBook = LogBook()

    override val settings: SettingsStore by lazy {
        SettingsStore(settingsStorage(File(noBackupFilesDir, "settings.preferences_pb")), scope)
    }

    private val _choicesInUse = MutableStateFlow<ConnectChoices?>(null)

    /** What the latest attempt to connect went by. The settings may say something else by now. */
    val choicesInUse: StateFlow<ConnectChoices?> = _choicesInUse.asStateFlow()

    private val _languageChanges = MutableSharedFlow<Unit>(extraBufferCapacity = 1, onBufferOverflow = DROP_OLDEST)
    override val languageChanges: SharedFlow<Unit> = _languageChanges.asSharedFlow()

    private val engine by lazy { ExecTorEngine(this, onLog = ::log) }

    /** Such as 0.4.9.18. Tor is asked when somebody first looks. Null until it answers, and if it cannot run here. */
    val torVersion: StateFlow<String?> = flow { emit(askTorVersion()) }.stateIn(scope, SharingStarted.Lazily, null)

    private val _look by lazy { MutableStateFlow(appLook()) }
    val look: StateFlow<AppLook> get() = _look.asStateFlow()

    private val phone by lazy { AndroidPhone(this) }
    private val networkMemory by lazy { FileNetworkMemory(File(noBackupFilesDir, "smartconnect.json")) }
    private val countries by lazy { CountryFinder(phone, networkMemory) { settings.loaded.first().country } }
    internal val bridges by lazy {
        BridgeStore(
            directory = File(noBackupFilesDir, "bridges"),
            installedAtMillis = packageManager.getPackageInfo(packageName, 0).lastUpdateTime,
            bundled = { name -> assets.open("bridges/$name").use { it.readBytes().decodeToString() } },
        )
    }
    private val moat by lazy {
        val lyrebird = LyrebirdTransport(this, onLog = ::log)
        MoatClient(bridges, ::log) { request -> lyrebird.withMeek { request(MeekHttp(it, Moat.MEEK_TARGETS)) } }
    }

    internal val refresher by lazy { BridgeRefresher(bridges, ::likelyCountry, ::log) }

    /** For scans. Smart Connect has its own, so that a scan never keeps it waiting. */
    internal val servers: ServerCheck by lazy { SocketServerCheck() }

    /** Of the user's own bridges. */
    internal val lastChecks by lazy { LastChecks(TextFile(File(noBackupFilesDir, "checks.json")), scope) }

    internal val networks by lazy { AndroidNetworkMonitor(this, TunnelAddresses.INTERFACE) }
    private val updates by lazy {
        UpdateCheck(TextFile(File(noBackupFilesDir, "latest.json")), BuildConfig.VERSION_CODE, scope)
    }

    /** Null as long as this is the newest version that the app knows of. */
    val newVersion: StateFlow<LatestVersion?> get() = updates.newer

    /** Null if a store tells people about new versions. */
    val updateStatus: StateFlow<UpdateStatus>? get() = if (BuildConfig.CHECKS_FOR_UPDATES) updates.status else null

    fun checkForUpdates() = updates.askNow()

    override val connection: ConnectionController by lazy {
        val connector = SmartConnector(
            engine = engine,
            phone = phone,
            networks = networks,
            memory = networkMemory,
            countries = countries,
            bridges = bridges,
            moat = moat,
            refresher = refresher,
            choices = { settings.loaded.first().connectChoices().also { _choicesInUse.value = it } },
            log = ::log,
            updates = updates.takeIf { BuildConfig.CHECKS_FOR_UPDATES },
        )
        // Every connection asks anew what is installed, because apps come and go.
        val options = combine(settings.loaded, appInstalls().onStart { emit(Unit) }) { settings, _ ->
            settings.vpnOptions(packageManager::isInstalled).withUids(packageManager::uidOf)
        }.distinctUntilChanged()
        createConnection(this, connector, networks, options, ::log)
    }

    val vpn: VpnLauncher by lazy { VpnLauncher(this, connection, settings) }

    override fun launchInBackground(block: suspend () -> Unit) {
        scope.launch { block() }
    }

    /** In case the app ended before the user had left the screen where the icon was changed. */
    override fun onCreate() {
        super.onCreate()
        recordCrashes()
        showLastCrash()
        takeOwnIconAway()
    }

    /** Keeps the stack trace of an uncaught exception for the next start, then lets Android end the process as usual. */
    private fun recordCrashes() {
        val previous = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            CrashRecord.save(noBackupFilesDir, thread, error)
            previous?.uncaughtException(thread, error)
        }
    }

    /** Puts the previous crash into the log, where people copy it for a report. It is shown once. */
    private fun showLastCrash() {
        val crash = CrashRecord.take(noBackupFilesDir) ?: return
        log("The app crashed last time:")
        for (line in crash.lineSequence()) if (line.isNotEmpty()) log(line)
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        languageMayHaveChanged()
    }

    /** Before Android 13 a language chosen in the app starts only its activities again, so these have to call this. */
    fun languageMayHaveChanged() {
        _languageChanges.tryEmit(Unit)
    }

    /** Changes the icon and the name of the app everywhere, except in the VPN settings: there it is done when connecting. */
    fun changeLook(look: AppLook) {
        changeAppLook(look)
        _look.value = look
        StatusNotification(this).update(connection.state.value)
    }

    /**
     * Asks Tor's bridge service for bridges for the user's country, which works without a connection. Takes up to
     * half a minute, and cancelling it is fine. The next connect uses the bridges without any further step.
     */
    suspend fun askForBridges(): BridgeAnswer = moat.askForBridges(likelyCountry())

    /** The country in the settings, or else where the phone seems to be. Two capital letters, null if unknown. */
    suspend fun likelyCountry(): String? = countries.find()?.code

    private suspend fun askTorVersion(): String? = try {
        torVersionNumber(engine.checkBinary())
    } catch (_: TorStartException) {
        null
    }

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

    /** Smart Connect starts again as on the first day. */
    fun forgetNetworks() {
        scope.launch { networkMemory.update { NetworkMemory() } }
    }

    internal fun log(text: String) {
        val line = logBook.add(text)
        if (BuildConfig.DEBUG) Log.i("OnionHop", line.text)
    }
}
