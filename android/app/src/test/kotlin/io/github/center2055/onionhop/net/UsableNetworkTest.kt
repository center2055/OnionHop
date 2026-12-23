package io.github.center2055.onionhop.net

import io.github.center2055.onionhop.net.NetworkStatus.Offline
import io.github.center2055.onionhop.net.NetworkStatus.Online
import io.github.center2055.onionhop.vpn.FakeNetworks
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class UsableNetworkTest {
    private var waited = 0
    private val alarms = mutableListOf<Long>()

    /** Its alarm never rings, as if the phone were awake and the timeout came first. */
    private fun usable(networks: FakeNetworks) = UsableNetwork(networks) {
        alarms += it
        awaitCancellation()
    }

    @Test
    fun `a network that is there is used at once`() = runTest {
        assertEquals(Online(1), usable(FakeNetworks(Online(1))).await { waited++ })
        assertEquals(0, waited)
        assertEquals(0, currentTime)
    }

    @Test
    fun `a network that Android reports a moment later is not called missing`() = runTest {
        val networks = FakeNetworks(Offline)
        launch {
            delay(200)
            networks.status.value = Online(1)
        }
        usable(networks).await { waited++ }
        assertEquals(0, waited)
    }

    @Test
    fun `waits for the sign-in`() = runTest {
        val networks = FakeNetworks(Online(1, captivePortal = true))
        launch {
            delay(30_000)
            networks.status.value = Online(1)
        }
        assertEquals(Online(1), usable(networks).await { waited++ })
        assertEquals(1, waited)
        assertEquals(30_000, currentTime)
    }

    @Test
    fun `a sign-in page that never goes away is tried after a minute, and then without waiting`() = runTest {
        val portal = Online(1, captivePortal = true)
        val usable = usable(FakeNetworks(portal))
        assertEquals(portal, usable.await { waited++ })
        assertEquals(61_000, currentTime)
        usable.await { waited++ }
        assertEquals(1, waited)
        assertEquals(61_000, currentTime)
        assertEquals(listOf(60_000L), alarms)
    }

    @Test
    fun `while the phone sleeps an alarm ends the wait for the sign-in`() = runTest {
        val portal = Online(1, captivePortal = true)
        val usable = UsableNetwork(FakeNetworks(portal)) { delay(20_000) } // the clock of this test stood still
        assertEquals(portal, usable.await { waited++ })
        assertEquals(21_000, currentTime)
    }

    @Test
    fun `work ends when the network is replaced, but not for a short gap`() = runTest {
        val networks = FakeNetworks(Online(1))
        val work = async { networks.whileOn(Online(1)) { delay(10_000); "done" } }
        delay(100)
        networks.status.value = Offline
        delay(900)
        networks.status.value = Online(1)
        assertEquals("done", work.await())
        assertEquals(10_000, currentTime)

        val replaced = async { networks.whileOn(Online(1)) { delay(10_000); "done" } }
        delay(100)
        networks.status.value = Online(2)
        assertNull(replaced.await())
        assertEquals(11_100, currentTime)
    }
}
