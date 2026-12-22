package io.github.center2055.onionhop.probe

import android.content.ContentProvider
import android.content.ContentValues
import android.database.Cursor
import android.net.Uri
import android.os.Bundle
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URL

/**
 * Asked with: adb shell content call --uri content://io.github.center2055.onionhop.probe --method tor
 * The answers never contain an address, because test logs are public.
 */
class ProbeProvider : ContentProvider() {
    override fun call(method: String, arg: String?, extras: Bundle?): Bundle {
        val answer = try {
            when (method) {
                "tor" -> usesTor()
                "udp" -> udpAnswers()
                "ipv6" -> ipv6Connects()
                else -> "unknown method"
            }
        } catch (e: IOException) {
            "failed: ${e.javaClass.simpleName}"
        }
        return Bundle().apply { putString(method, answer) }
    }

    /** Also proves that names are resolved. */
    private fun usesTor(): String {
        val connection = URL("https://check.torproject.org/api/ip").openConnection().apply {
            connectTimeout = TIMEOUT_MILLIS
            readTimeout = TIMEOUT_MILLIS
            // Otherwise the next question may reuse a connection from before the VPN, which Android has cut.
            setRequestProperty("Connection", "close")
        }
        val answer = connection.getInputStream().use { it.readBytes().decodeToString() }
        return if ("\"IsTor\":true" in answer) "yes" else "no"
    }

    /** A DNS question straight to a public server, past the phone's own DNS. */
    private fun udpAnswers(): String = DatagramSocket().use { socket ->
        socket.soTimeout = SHORT_TIMEOUT_MILLIS
        socket.connect(InetAddress.getByName("1.1.1.1"), 53)
        socket.send(DatagramPacket(DNS_QUESTION, DNS_QUESTION.size))
        socket.receive(DatagramPacket(ByteArray(512), 512))
        "answered"
    }

    private fun ipv6Connects(): String = Socket().use { socket ->
        socket.connect(InetSocketAddress(InetAddress.getByName("2606:4700:4700::1111"), 443), SHORT_TIMEOUT_MILLIS)
        "connected"
    }

    override fun onCreate() = true
    override fun query(uri: Uri, columns: Array<String>?, where: String?, args: Array<String>?, order: String?): Cursor? = null
    override fun getType(uri: Uri): String? = null
    override fun insert(uri: Uri, values: ContentValues?): Uri? = null
    override fun delete(uri: Uri, where: String?, args: Array<String>?) = 0
    override fun update(uri: Uri, values: ContentValues?, where: String?, args: Array<String>?) = 0

    private companion object {
        const val TIMEOUT_MILLIS = 40_000
        const val SHORT_TIMEOUT_MILLIS = 4_000

        /** Asks for the A record of example.com. */
        val DNS_QUESTION = byteArrayOf(0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0) +
            byteArrayOf(7) + "example".toByteArray() + byteArrayOf(3) + "com".toByteArray() +
            byteArrayOf(0, 0, 1, 0, 1)
    }
}
