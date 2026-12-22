package io.github.center2055.onionhop.selftest

import android.content.Intent
import android.net.VpnService
import io.github.center2055.onionhop.hev.TProxyService
import java.io.File
import java.util.concurrent.LinkedBlockingQueue
import kotlin.concurrent.thread

/** Opens a VPN for one unused test network only, runs the tunnel in it for a moment and closes it again. */
class SelfTestVpnService : VpnService() {
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        thread {
            results.put(SelfTest.step("Open the VPN") { openAndClose() })
            stopSelf()
        }
        return START_NOT_STICKY
    }

    private fun openAndClose(): String {
        val tun = Builder().setSession("OnionHop self-test").setMtu(8500)
            .addAddress("198.18.0.1", 32).addRoute("192.0.2.0", 24).establish()
        checkNotNull(tun) { "Android did not allow the VPN" }
        val config = File(noBackupFilesDir, "selftest-hev.yml")
        config.writeText(
            """
            tunnel:
              mtu: 8500
            socks5:
              address: 127.0.0.1
              port: 1
              udp: 'reject'
            misc:
              log-level: error
            """.trimIndent() + "\n",
        )
        try {
            check(TProxyService.TProxyStartService(config.path, tun.fd)) { "the tunnel did not start" }
            Thread.sleep(300)
            check(TProxyService.TProxyIsRunning()) { "the tunnel stopped at once" }
            TProxyService.TProxyStopService()
            check(!TProxyService.TProxyIsRunning()) { "the tunnel did not stop" }
        } finally {
            tun.close()
            config.delete()
        }
        return "opened, ran and closed"
    }

    companion object {
        val results = LinkedBlockingQueue<SelfTest.Result>()
    }
}
