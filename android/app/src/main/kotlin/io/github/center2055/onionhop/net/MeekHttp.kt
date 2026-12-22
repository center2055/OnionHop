package io.github.center2055.onionhop.net

import io.github.center2055.onionhop.engine.MeekTunnel
import java.net.InetAddress
import java.net.Proxy
import okhttp3.Dns
import okhttp3.OkHttpClient
import okhttp3.Request

/**
 * Web requests to the one service behind [targets], see [MeekTunnel.socketFactory]. Every connection ends up there,
 * so a request to any other website fails at the certificate check.
 */
class MeekHttp(tunnel: MeekTunnel, targets: String) : WebRoute {
    private val client = OkHttpClient.Builder()
        .socketFactory(tunnel.socketFactory(targets))
        .proxy(Proxy.NO_PROXY)
        .dns(NoLookup)
        .followRedirects(false)
        .build()

    override suspend fun fetch(request: Request, maxBytes: Long): WebText = client.fetchText(request, maxBytes)

    /** The tunnel ignores the address, but OkHttp wants one. Looking it up would tell the provider about Tor. */
    private object NoLookup : Dns {
        /** Reserved for documentation, so nobody has it. */
        private val NOWHERE = byteArrayOf(192.toByte(), 0, 2, 1)

        override fun lookup(hostname: String): List<InetAddress> = listOf(InetAddress.getByAddress(hostname, NOWHERE))
    }
}
