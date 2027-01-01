package io.github.center2055.onionhop

import android.Manifest
import android.app.KeyguardManager
import android.content.ActivityNotFoundException
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.os.Build
import android.os.Bundle
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts.RequestPermission
import androidx.activity.result.contract.ActivityResultContracts.StartActivityForResult
import androidx.activity.viewModels
import androidx.appcompat.app.AppCompatActivity
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.core.splashscreen.SplashScreen.Companion.installSplashScreen
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import io.github.center2055.onionhop.look.AppLock
import io.github.center2055.onionhop.look.asksForLockAtOnce
import io.github.center2055.onionhop.look.showInRecentApps
import io.github.center2055.onionhop.look.takeOwnIconAway
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.connectChoices
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.LockScreen
import io.github.center2055.onionhop.ui.OnionHopScreens
import io.github.center2055.onionhop.ui.bridge.needsReconnect
import io.github.center2055.onionhop.ui.home.Notices
import io.github.center2055.onionhop.ui.settings.hasScreenLock
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.isDark
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

/**
 * Shows the screens and asks for the permissions that a connection needs. To open it, use `openAppIntent()`: people may
 * have given the app another icon and name.
 */
class AppActivity : AppCompatActivity() {
    private val app get() = application as OnionHopApp
    private val lock: AppLock by viewModels()

    private val screenLock = registerForActivityResult(StartActivityForResult()) { lock.answered(it.resultCode == RESULT_OK) }

    private val vpnPermission = registerForActivityResult(StartActivityForResult()) { result ->
        val granted = result.resultCode == RESULT_OK
        lifecycleScope.launch {
            app.vpn.onPermissionResult(granted)
            if (granted) askForNotifications()
        }
    }

    /** Nothing depends on the answer: without the permission Android just does not show the status. */
    private val notificationPermission = registerForActivityResult(RequestPermission()) {}

    private val actions = object : ConnectionActions {
        override fun connect() {
            lifecycleScope.launch {
                val dialog = app.vpn.connect()
                if (dialog != null) vpnPermission.launch(dialog) else askForNotifications()
            }
        }

        override fun disconnect() = app.connection.disconnect()
        override fun reconnect() = app.connection.reconnect()
        override fun newIdentity() = app.connection.newIdentity()
        override suspend fun route() = app.connection.route()
        override suspend fun traffic() = app.connection.traffic()
        override suspend fun likelyCountry() = app.likelyCountry()
        override suspend fun askForBridges() = app.askForBridges()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        installSplashScreen().setKeepOnScreenCondition { app.settings.settings.value == null }
        super.onCreate(savedInstanceState)
        app.languageMayHaveChanged()
        setContent {
            val settings by app.settings.settings.collectAsStateWithLifecycle()
            settings?.let { Content(it) }
        }
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.RESUMED) {
                val settings = app.settings.loaded.first()
                val shouldAsk = lock.shown(isNeeded = settings.askForScreenLock && hasScreenLock())
                if (shouldAsk && app.look.value.asksForLockAtOnce()) askForScreenLock()
            }
        }
    }

    override fun onStart() {
        super.onStart()
        lock.cameBack()
    }

    override fun onStop() {
        super.onStop()
        if (isChangingConfigurations) return
        lock.left()
        if (!lock.hasOpenedOtherApp) takeOwnIconAway()
    }

    /** Everything that the app itself opens passes here. */
    @Deprecated("Deprecated in Java")
    override fun startActivityForResult(intent: Intent, requestCode: Int, options: Bundle?) {
        super.startActivityForResult(intent, requestCode, options)
        lock.openedOtherApp()
    }

    /** Old, but it works on every version of Android, accepts fingerprints and needs no library. */
    private fun askForScreenLock() {
        @Suppress("DEPRECATION")
        val question = getSystemService(KeyguardManager::class.java).createConfirmDeviceCredentialIntent(null, null)
        // A phone that cannot ask must not lock anybody out.
        if (question == null) return lock.answered(confirmed = true)
        lock.asking()
        try {
            screenLock.launch(question)
        } catch (_: ActivityNotFoundException) {
            lock.answered(confirmed = true)
        }
    }

    @Composable
    private fun Content(settings: Settings) {
        val look by app.look.collectAsStateWithLifecycle()
        val screens = rememberSaveableStateHolder()
        SystemBarIcons(settings.theme.isDark())
        LaunchedEffect(look, settings.askForScreenLock) {
            showInRecentApps(look, isBlank = look.isHidden || settings.askForScreenLock)
        }
        OnionHopTheme(settings.theme, settings.dynamicColour) {
            if (settings.askForScreenLock && !lock.isOpen) {
                LockScreen(look, onUnlock = ::askForScreenLock)
            } else {
                // After unlocking people are where they were.
                screens.SaveableStateProvider("screens") { Screens(settings) }
            }
        }
    }

    @Composable
    private fun Screens(settings: Settings) {
        val connection by app.connection.state.collectAsStateWithLifecycle()
        val systemVpn by app.connection.systemVpn.collectAsStateWithLifecycle()
        val choicesInUse by app.choicesInUse.collectAsStateWithLifecycle()
        val newVersion by app.newVersion.collectAsStateWithLifecycle()
        val needsReconnect = connection.needsReconnect(choicesInUse, remember(settings) { settings.connectChoices() })
        OnionHopScreens(
            connection, systemVpn.lockdown, needsReconnect, actions, settings, app::changeSettings, app.logBook,
            Notices(newVersion), app.torVersion, app.updateStatus, app::checkForUpdates,
        )
    }

    /** The app's theme may differ from the one of the phone, which Android would go by. */
    @Composable
    private fun SystemBarIcons(darkTheme: Boolean) = LaunchedEffect(darkTheme) {
        val style = SystemBarStyle.auto(Color.TRANSPARENT, Color.TRANSPARENT) { darkTheme }
        enableEdgeToEdge(statusBarStyle = style, navigationBarStyle = style)
    }

    /**
     * Called when a connection starts, because then it is clear what the notification is for. Android gives a reason
     * to explain the request again after the user has said no. We take the no for an answer instead.
     */
    private fun askForNotifications() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) return
        val permission = Manifest.permission.POST_NOTIFICATIONS
        val granted = checkSelfPermission(permission) == PackageManager.PERMISSION_GRANTED
        if (!granted && !shouldShowRequestPermissionRationale(permission)) notificationPermission.launch(permission)
    }
}
