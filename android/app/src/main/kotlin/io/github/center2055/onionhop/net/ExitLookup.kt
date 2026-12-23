package io.github.center2055.onionhop.net

import java.io.IOException
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/** The address websites see at the moment. */
fun interface ExitLookup {
    /**
     * Null if nobody answered; that says nothing about the connection itself. [whileOpen] gets the server (host:port)
     * while the request to it is open, because only then Tor can tell which circuit it takes.
     */
    suspend fun exitIp(socksPort: Int, whileOpen: suspend (server: String) -> Unit): String?
}

/** Asks the Tor Project, through Tor. */
class TorProjectExitLookup(private val url: String = CHECK_URL) : ExitLookup {
    override suspend fun exitIp(socksPort: Int, whileOpen: suspend (server: String) -> Unit): String? = try {
        withTimeoutOrNull(ANSWER_LIMIT_MILLIS) {
            TorHttp(socksPort).get(url) { response ->
                // Before the answer is read: its last byte closes the connection.
                runBlocking { whileOpen(response.request.url.run { "$host:$port" }) }
                if (response.isSuccessful) parseExitIp(response.peekBody(MAX_ANSWER_BYTES).string()) else null
            }
        }
    } catch (_: IOException) {
        null
    }

    private companion object {
        const val CHECK_URL = "https://check.torproject.org/api/ip"
        const val ANSWER_LIMIT_MILLIS = 25_000L
        const val MAX_ANSWER_BYTES = 1_024L
    }
}

@Serializable
private data class CheckAnswer(@SerialName("IP") val ip: String)

private val lenientJson = Json { ignoreUnknownKeys = true }

/** Longest text of an IPv6 address with an IPv4 tail. */
private val ipCharacters = Regex("[0-9a-fA-F:.]{2,45}")

/** The address goes into a question to Tor's control port later, so nothing but an address may pass. */
internal fun parseExitIp(json: String): String? = try {
    lenientJson.decodeFromString<CheckAnswer>(json).ip.takeIf(ipCharacters::matches)
} catch (_: IllegalArgumentException) {
    null
}
