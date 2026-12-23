package io.github.center2055.onionhop.vpn

import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Test

class AndroidStandbyTest {
    private val standby = AndroidStandby(InstrumentationRegistry.getInstrumentation().targetContext)

    /** Android rings such an alarm late, but not much later. */
    @Test
    fun theAlarmRings() = runBlocking {
        withTimeout(60_000) { standby.awaitAlarm(5_000) }
    }
}
