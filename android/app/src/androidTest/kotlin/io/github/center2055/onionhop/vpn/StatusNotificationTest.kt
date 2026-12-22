package io.github.center2055.onionhop.vpn

import android.os.Build
import androidx.test.filters.SdkSuppress
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.AppScope
import io.github.center2055.onionhop.ConnectionState
import io.github.center2055.onionhop.core.Transport
import org.junit.Assert.assertEquals
import org.junit.Test

class StatusNotificationTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext

    @Test
    @SdkSuppress(minSdkVersion = Build.VERSION_CODES.S)
    fun onlyDisconnectAsksToUnlockThePhone() {
        val connected = ConnectionState.Connected(0, Transport.DIRECT, exit = null, AppScope.All)
        val actions = StatusNotification(context).build(connected).actions
        assertEquals(listOf(true, false), actions.map { it.isAuthenticationRequired })
    }
}
