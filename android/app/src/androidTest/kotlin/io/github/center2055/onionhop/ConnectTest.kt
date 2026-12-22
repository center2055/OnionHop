package io.github.center2055.onionhop

import android.os.Build
import android.os.ParcelFileDescriptor.AutoCloseInputStream
import android.util.Log
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith

/** Connects to the real Tor network. */
@RunWith(AndroidJUnit4::class)
class ConnectTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val app = instrumentation.targetContext.applicationContext as OnionHopApp

    @Before
    fun openApp() {
        shell("appops set ${app.packageName} ACTIVATE_VPN allow")
        shell("am start -W -n ${app.packageName}/${MainActivity::class.java.name}")
    }

    @After
    fun disconnect() = runBlocking {
        app.connection.disconnect()
        awaitState { it is ConnectionState.Off }
        Unit
    }

    @Test
    fun otherAppsUseTorWhileConnected() = runBlocking {
        instrumentation.runOnMainSync { assertNull("VPN consent is missing", app.vpn.connect()) }
        val end = awaitState { it is ConnectionState.Connected || it is ConnectionState.Failed }
        assertTrue("ended with $end", end is ConnectionState.Connected)

        // The shell is another user than this app, so it goes through the VPN. Older images have no curl.
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val answer = shell("curl -sS -m 60 --retry 2 --retry-all-errors https://check.torproject.org/api/ip")
            assertTrue("not through Tor: ${answer.length} characters", "\"IsTor\":true" in answer.replace(" ", ""))
        }
    }

    private suspend fun awaitState(wanted: (ConnectionState) -> Boolean): ConnectionState =
        withTimeout(CONNECT_LIMIT_MILLIS) {
            app.connection.state.first { state ->
                Log.i("ConnectTest", state.javaClass.simpleName)
                wanted(state)
            }
        }

    private fun shell(command: String): String =
        AutoCloseInputStream(instrumentation.uiAutomation.executeShellCommand(command)).use { it.readBytes().decodeToString() }

    private companion object {
        const val CONNECT_LIMIT_MILLIS = 360_000L
    }
}
