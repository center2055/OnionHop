package io.github.center2055.onionhop

import android.os.ParcelFileDescriptor.AutoCloseInputStream
import android.util.Log
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.connect.RefreshResult
import io.github.center2055.onionhop.look.AppLook
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Assert.assertEquals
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
        shell("am start -W -n ${app.packageName}/${AppLook.ONIONHOP.alias}")
    }

    @After
    fun disconnect() = runBlocking {
        app.connection.disconnect()
        awaitState { it is ConnectionState.Off }
        Unit
    }

    @Test
    fun otherAppsUseTorWhileConnected() = runBlocking {
        assertEquals("the probe must notice when Tor is not used", "no", probe("tor"))
        probe("udp") // only for the log: shows what this emulator does without the VPN
        instrumentation.runOnMainSync { assertNull("VPN consent is missing", app.vpn.connect()) }
        val end = awaitState { it is ConnectionState.Connected || it is ConnectionState.Failed }
        assertTrue("ended with $end", end is ConnectionState.Connected)

        assertEquals("yes", probe("tor"))
        val traffic = app.connection.traffic().total
        assertTrue("counted $traffic", traffic.sent > 0 && traffic.received > 0)
        assertTrue("UDP leaves the phone", probe("udp").startsWith("failed"))
        assertTrue("IPv6 leaves the phone", probe("ipv6").startsWith("failed"))
        assertTrue("the bridge lists cannot be renewed", renewsBridges())
    }

    /** As a tap on the button does. The daily renewal may have been faster. */
    private suspend fun renewsBridges(): Boolean = (1..PROBE_TRIES).any {
        val result = app.refresher.refreshNow()
        Log.i("ConnectTest", "renewing: $result")
        result != RefreshResult.FAILED
    }

    /** Asks the probe, which is another app and so goes through the VPN. A single route through Tor may be broken. */
    private fun probe(method: String): String {
        var answer = ""
        repeat(PROBE_TRIES) {
            val output = shell("content call --uri content://io.github.center2055.onionhop.probe --method $method")
            answer = output.substringAfter("$method=", output).substringBefore("}]").trim()
            Log.i("ConnectTest", "$method: $answer")
            if (!answer.startsWith("failed")) return answer
            Thread.sleep(PROBE_PAUSE_MILLIS)
        }
        return answer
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
        const val PROBE_TRIES = 3

        /** Android remembers a failed name lookup for two seconds. */
        const val PROBE_PAUSE_MILLIS = 3_000L
    }
}
