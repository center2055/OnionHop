package io.github.center2055.onionhop.net

import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.UnknownHostException
import java.time.Duration
import java.util.concurrent.TimeUnit
import okhttp3.ConnectionPool
import okhttp3.Dns
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response

/**
 * The only way this app makes web requests. This app is outside its own VPN, so a plain client would show the user's
 * real address; that is why there is no way to get one without Tor's SOCKS port.
 */
class TorHttp(socksPort: Int) : WebRoute {
    private val client = OkHttpClient.Builder()
        .proxy(Proxy(Proxy.Type.SOCKS, InetSocketAddress(LOOPBACK, socksPort)))
        .dns(NoLocalLookup)
        // A kept connection would stay on its old route after "New identity".
        .connectionPool(ConnectionPool(0, 1, TimeUnit.SECONDS))
        .connectTimeout(SILENCE_LIMIT)
        .readTimeout(SILENCE_LIMIT)
        .build()

    /**
     * Sends a GET request. [read] runs on a background thread, and the response is closed after it. There is no limit
     * for the whole request: the caller knows how much it asks for and sets one.
     */
    @Throws(IOException::class)
    suspend fun <T> get(url: String, read: (Response) -> T): T = client.send(Request.Builder().url(url).build(), read)

    override suspend fun fetch(request: Request, maxBytes: Long): WebText = client.fetchText(request, maxBytes)

    /** Tor resolves host names. If anything here ever asked the phone to do it, fail instead of telling the provider. */
    private object NoLocalLookup : Dns {
        override fun lookup(hostname: String): List<InetAddress> =
            throw UnknownHostException("names are resolved by Tor only")
    }

    private companion object {
        /** Enough for Tor to give up a stalled route and try another one. */
        val SILENCE_LIMIT: Duration = Duration.ofSeconds(25)
    }
}
