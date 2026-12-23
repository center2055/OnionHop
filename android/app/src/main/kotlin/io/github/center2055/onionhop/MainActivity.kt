package io.github.center2055.onionhop

import android.Manifest
import android.content.pm.PackageManager
import android.graphics.Color
import android.os.Build
import android.os.Bundle
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts.RequestPermission
import androidx.activity.result.contract.ActivityResultContracts.StartActivityForResult
import androidx.appcompat.app.AppCompatActivity
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.core.splashscreen.SplashScreen.Companion.installSplashScreen
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.connectChoices
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.ui.OnionHopScreens
import io.github.center2055.onionhop.ui.bridge.needsReconnect
import io.github.center2055.onionhop.ui.home.Notices
import io.github.center2055.onionhop.ui.theme.OnionHopTheme
import io.github.center2055.onionhop.ui.theme.isDark

/** Shows the screens and asks for the permissions that a connection needs. */
class MainActivity : AppCompatActivity() {
    private val app get() = application as OnionHopApp

    private val vpnPermission = registerForActivityResult(StartActivityForResult()) { result ->
        val granted = result.resultCode == RESULT_OK
        app.vpn.onPermissionResult(granted)
        if (granted) askForNotifications()
    }

    /** Nothing depends on the answer: without the permission Android just does not show the status. */
    private val notificationPermission = registerForActivityResult(RequestPermission()) {}

    private val actions = object : ConnectionActions {
        override fun connect() {
            val dialog = app.vpn.connect()
            if (dialog != null) vpnPermission.launch(dialog) else askForNotifications()
        }

        override fun disconnect() = app.connection.disconnect()
        override fun reconnect() = app.connection.reconnect()
        override fun newIdentity() = app.connection.newIdentity()
        override suspend fun route() = app.connection.route()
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
    }

    @Composable
    private fun Content(settings: Settings) {
        val connection by app.connection.state.collectAsStateWithLifecycle()
        val systemVpn by app.connection.systemVpn.collectAsStateWithLifecycle()
        val choicesInUse by app.choicesInUse.collectAsStateWithLifecycle()
        val hasFixedPrivateDns by app.hasFixedPrivateDns.collectAsStateWithLifecycle()
        val newVersion by app.newVersion.collectAsStateWithLifecycle()
        val needsReconnect = connection.needsReconnect(choicesInUse, remember(settings) { settings.connectChoices() })
        SystemBarIcons(settings.theme.isDark())
        OnionHopTheme(settings.theme, settings.dynamicColour) {
            OnionHopScreens(
                connection, systemVpn.lockdown, needsReconnect, actions, settings, app::changeSettings, app.logBook,
                Notices(hasFixedPrivateDns, newVersion), app.torVersion,
            )
        }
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
