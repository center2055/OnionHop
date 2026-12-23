package io.github.center2055.onionhop.probe

import android.content.ContentProvider
import android.content.ContentValues
import android.database.Cursor
import android.net.Uri
import android.os.Bundle
import android.os.SystemClock
import java.io.File
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URL
import java.util.concurrent.ConcurrentLinkedQueue
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

/**
 * Asked with: adb shell content call --uri content://io.github.center2055.onionhop.probe --method tor
 * The answers never contain an address, because test logs are public.
 */
class ProbeProvider : ContentProvider() {
    @Volatile private var isWatching = false

    override fun call(method: String, arg: String?, extras: Bundle?): Bundle {
        if (method == "watch") return watch()
        val answer = try {
            when (method) {
                "tor" -> if (askTor(TIMEOUT_MILLIS).isTor) "yes" else "no"
                "own" -> keepOwnAddress()
                "stop" -> if (isWatching) "yes".also { isWatching = false } else "no"
                "udp" -> udpAnswers()
                "ipv6" -> ipv6Connects()
                "site" -> loadSite(requireNotNull(arg))
                else -> "unknown method"
            }
        } catch (e: IOException) {
            "failed: ${e.javaClass.simpleName}"
        }
        return Bundle().apply { putString(method, answer) }
    }

    /** Asked without a VPN, so that [watch] knows the phone's own address. */
    private fun keepOwnAddress(): String {
        val answer = askTor(TIMEOUT_MILLIS)
        if (answer.isTor) return "tor"
        ownAddress.writeText(answer.address)
        return "kept"
    }

    /**
     * Asks twice a second until "stop", without waiting for the last answer: a blocked question can hang while the next
     * one gets out. "direct" counts the answers for the phone's own address. "unlisted" is any other address that is
     * not known as Tor's, which happens with new exits.
     */
    private fun watch(): Bundle {
        val own = ownAddress.readText()
        val directAt = ConcurrentLinkedQueue<Long>()
        val unlisted = AtomicInteger()
        val questions = Executors.newCachedThreadPool()
        isWatching = true
        while (isWatching) {
            // The exception of a question without an answer ends in the unused Future.
            questions.submit {
                val answer = askTor(SHORT_TIMEOUT_MILLIS)
                when {
                    answer.isTor -> Unit
                    answer.address == own -> directAt += SystemClock.elapsedRealtime()
                    else -> unlisted.incrementAndGet()
                }
            }
            Thread.sleep(WATCH_INTERVAL_MILLIS)
        }
        questions.shutdown()
        questions.awaitTermination(LAST_ANSWERS_SECONDS, TimeUnit.SECONDS)
        val seconds = if (directAt.isEmpty()) 0 else (directAt.max() - directAt.min()) / 1_000
        return Bundle().apply {
            putInt("direct", directAt.size)
            putLong("direct_seconds", seconds)
            putInt("unlisted", unlisted.get())
        }
    }

    private val ownAddress get() = File(checkNotNull(context).filesDir, "own-address")

    private class Answer(val isTor: Boolean, val address: String)

    /** Also proves that names are resolved. */
    private fun askTor(timeoutMillis: Int): Answer {
        val connection = URL("https://check.torproject.org/api/ip").openConnection().apply {
            connectTimeout = timeoutMillis
            readTimeout = timeoutMillis
            // Otherwise the next question may reuse a connection from before the VPN, which Android has cut.
            setRequestProperty("Connection", "close")
        }
        val answer = connection.getInputStream().use { it.readBytes().decodeToString() }
        val address = ADDRESS.find(answer)?.groupValues?.get(1) ?: throw IOException("Not an answer of the Tor check")
        return Answer("\"IsTor\":true" in answer, address)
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

    /** Any answer will do, because some websites turn Tor away. */
    private fun loadSite(url: String): String {
        val connection = (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = SITE_TIMEOUT_MILLIS
            readTimeout = SITE_TIMEOUT_MILLIS
            setRequestProperty("Connection", "close")
        }
        return try {
            if (connection.responseCode > 0) "loaded" else "failed: not HTTP"
        } finally {
            connection.disconnect()
        }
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
        const val SITE_TIMEOUT_MILLIS = 20_000
        const val WATCH_INTERVAL_MILLIS = 500L
        const val LAST_ANSWERS_SECONDS = 10L
        val ADDRESS = Regex("\"IP\":\"([^\"]+)\"")

        /** Asks for the A record of example.com. */
        val DNS_QUESTION = byteArrayOf(0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0) +
            byteArrayOf(7) + "example".toByteArray() + byteArrayOf(3) + "com".toByteArray() +
            byteArrayOf(0, 0, 1, 0, 1)
    }
}
