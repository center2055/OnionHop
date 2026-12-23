package io.github.center2055.onionhop

import android.content.Intent
import android.net.VpnService
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.center2055.onionhop.selftest.SelfTest
import io.github.center2055.onionhop.selftest.SelfTestVpnService
import java.util.concurrent.TimeUnit
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class SelfTestTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val test = SelfTest(context)

    private fun passes(r: SelfTest.Result?) {
        assertNotNull("no answer", r)
        assertTrue("${r!!.name}: ${r.detail}", r.ok)
    }

    @Test fun torRuns() = passes(test.torVersion())
    @Test fun lyrebirdRuns() = passes(test.lyrebirdVersion())
    @Test fun torAnswersOnItsControlSocket() = repeat(5) { passes(test.torControl()) }
    @Test fun tunnelLoads() = passes(test.tunnelLibrary())

    @Test fun vpnOpensAndTunnelRuns() {
        InstrumentationRegistry.getInstrumentation().uiAutomation
            .executeShellCommand("appops set ${context.packageName} ACTIVATE_VPN allow").close()
        Thread.sleep(1000)
        assertNull("VPN consent is missing", VpnService.prepare(context))
        repeat(5) {
            context.startService(Intent(context, SelfTestVpnService::class.java))
            passes(SelfTestVpnService.results.poll(15, TimeUnit.SECONDS))
        }
    }
}
