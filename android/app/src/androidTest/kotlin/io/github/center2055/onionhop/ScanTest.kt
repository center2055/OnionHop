package io.github.center2055.onionhop

import android.util.Log
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.connect.BridgeScan
import io.github.center2055.onionhop.core.Transport
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

/** Asks real bridges, those that come with the app, and no more of them than it takes. */
@RunWith(AndroidJUnit4::class)
class ScanTest {
    private val app = InstrumentationRegistry.getInstrumentation().targetContext.applicationContext as OnionHopApp

    @Test
    fun someObfs4BridgesAnswer() = answersOf(Transport.OBFS4)

    @Test
    fun someWebtunnelBridgesAnswer() = answersOf(Transport.WEBTUNNEL)

    @Test
    fun someVanillaBridgesAnswer() = answersOf(Transport.VANILLA)

    private fun answersOf(transport: Transport) = runBlocking {
        val bridges = app.bridges.load(country = null).others.filter { it.transport == transport }.shuffled()
        val checked = withTimeout(LIMIT_MILLIS) { BridgeScan(app.servers).check(bridges, ENOUGH).toList() }
        val answers = checked.count { it.answered }
        // Without addresses, because everybody can read this log.
        Log.i("ConnectTest", "scan: $answers of ${checked.size} ${transport.id} bridges answered, ${bridges.size} known")
        assertTrue("$answers of ${checked.size} answered", answers == ENOUGH)
    }

    private companion object {
        const val ENOUGH = 3
        const val LIMIT_MILLIS = 120_000L
    }
}
