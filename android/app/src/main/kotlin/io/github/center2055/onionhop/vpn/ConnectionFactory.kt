package io.github.center2055.onionhop.vpn

import android.content.Context
import android.os.SystemClock
import io.github.center2055.onionhop.net.AndroidNetworkMonitor
import io.github.center2055.onionhop.net.TorProjectExitLookup
import java.io.File
import java.net.InetAddress
import java.net.ServerSocket
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.Flow

/** Puts the connection together with its Android parts. Call it once per process. */
fun createConnection(
    context: Context,
    connector: Connector,
    networks: AndroidNetworkMonitor,
    options: Flow<VpnOptions>,
    log: (String) -> Unit,
): ConnectionController {
    val memory = VpnMemory(context)
    val engine = HevEngine(File(context.noBackupFilesDir, "hev.yml"), memory)
    val parts = ConnectionParts(
        connector = connector,
        tunnel = TunSession(engine, networks::hasVpn),
        networks = networks,
        exits = TorProjectExitLookup(),
        options = options,
        memory = memory,
        freePort = ::freeLoopbackPort,
        elapsedRealtime = SystemClock::elapsedRealtime,
        log = log,
    )
    return ConnectionController(parts, CoroutineScope(SupervisorJob() + Dispatchers.Default.limitedParallelism(1)))
}

private fun freeLoopbackPort(): Int = ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { it.localPort }
