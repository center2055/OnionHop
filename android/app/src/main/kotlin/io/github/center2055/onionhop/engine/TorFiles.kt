package io.github.center2055.onionhop.engine

import android.content.Context
import java.io.File
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.nio.file.attribute.PosixFilePermissions

/** Where Tor keeps its files. */
internal class TorFiles(private val context: Context) {
    private val home = File(context.noBackupFilesDir, "tor")
    private val ipc = File(context.filesDir, "tor-ipc")

    val data = File(home, "data")
    val geoIp = File(home, "geoip")

    /** Written by Tor. */
    val relayList = File(data, "cached-microdesc-consensus")
    val torrc = File(home, "torrc")
    val controlSocket = File(ipc, "control")
    val cookie = File(ipc, "cookie")

    /** Makes everything ready for a new process, and removes the socket and the cookie of the last one. */
    fun prepare(torrcText: String) {
        Files.createDirectories(data.toPath())
        ipc.deleteRecursively()
        Files.createDirectories(ipc.toPath())
        // Tor refuses a socket in a directory that others can open.
        Files.setPosixFilePermissions(ipc.toPath(), PosixFilePermissions.fromString("rwx------"))
        if (geoIp.lastModified() < installTime()) {
            replace(geoIp) { file ->
                context.assets.open(GEOIP_ASSET).use { asset -> file.outputStream().use(asset::copyTo) }
            }
        }
        replace(torrc) { it.writeText(torrcText) }
    }

    fun isControlReady() = controlSocket.exists() && cookie.length() == COOKIE_BYTES

    private fun installTime() = context.packageManager.getPackageInfo(context.packageName, 0).lastUpdateTime

    /** Never leaves half a file under the final name, whenever the app is killed. */
    private fun replace(target: File, write: (File) -> Unit) {
        val temporary = File(target.path + ".tmp")
        write(temporary)
        Files.move(temporary.toPath(), target.toPath(), StandardCopyOption.ATOMIC_MOVE)
    }

    private companion object {
        const val GEOIP_ASSET = "tor/geoip"
        const val COOKIE_BYTES = 32L
    }
}
