package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.core.bridge.without
import io.github.center2055.onionhop.core.map.CircumventionMap
import io.github.center2055.onionhop.core.map.Collector
import io.github.center2055.onionhop.core.map.CountryBridges
import java.io.File
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** The bridges for one connect. */
internal class KnownBridges(
    /** What Tor's circumvention map says about the country. Null if Tor has no special advice for it. */
    val advice: CountryBridges?,
    /** Lines for the country: first those that Tor's bridge service gave, then those of the map. */
    val country: List<BridgeLine>,
    /** Lines for everybody. */
    val others: List<BridgeLine>,
)

/**
 * The bridges that come with the app, and newer ones in [directory], which must never be backed up. [bundled] reads
 * one of the app's own files. Those win again after an update of the app, because they are newer then.
 */
internal class BridgeStore(
    private val directory: File,
    private val installedAtMillis: Long,
    private val bundled: (name: String) -> String,
    private val io: CoroutineDispatcher = Dispatchers.IO,
) {
    private val map = textFile(MAP)
    private val fromTor = textFile("country.txt")

    /** Null while the bridges that came with the app are in use, also because an update of the app brought other ones. */
    val renewedAtMillis: Long? get() = map.savedAtMillis.takeIf { it > installedAtMillis }

    /** [country] is an upper-case code, or null if it is unknown. */
    suspend fun load(country: String?): KnownBridges = withContext(io) {
        val builtIn = readBridgeList(bundled("builtin.txt"))
        val advice = country?.let { currentMap()?.get(it) }
        KnownBridges(
            advice = advice,
            // Tor also answers with lines that everybody has, and those are the first to be blocked.
            country = (linesFromTor(country).without(builtIn) + advice?.lines.orEmpty()).distinct(),
            others = builtIn + Collector.TRANSPORTS.flatMap { list(it) },
        )
    }

    /** [json] must be a map that [CircumventionMap.parse] accepts. This also sets [renewedAtMillis]. */
    suspend fun saveMap(json: String) = map.write(json)

    suspend fun saveList(transport: Transport, lines: List<BridgeLine>) = listFile(transport).write(lines.asText())

    /** Keeps what Tor's bridge service gave for [country], in place of its last answer. */
    suspend fun saveFromTor(country: String?, lines: List<BridgeLine>) {
        if (lines.isNotEmpty()) fromTor.write(header(country) + lines.asText())
    }

    private suspend fun currentMap(): CircumventionMap? =
        map.readIfNewer()?.let(CircumventionMap::parse) ?: CircumventionMap.parse(bundled(MAP))

    private suspend fun list(transport: Transport): List<BridgeLine> {
        val saved = listFile(transport).readIfNewer()?.let(::readBridgeList).orEmpty()
        return saved.ifEmpty { readBridgeList(bundled(listName(transport))) }
    }

    private suspend fun linesFromTor(country: String?): List<BridgeLine> =
        fromTor.readIfNewer()?.takeIf { it.startsWith(header(country)) }?.let(::readBridgeList).orEmpty()

    private suspend fun TextFile.readIfNewer(): String? = if (savedAtMillis > installedAtMillis) read() else null

    private fun listFile(transport: Transport) = textFile(listName(transport))

    private fun textFile(name: String) = TextFile(File(directory, name), io)

    private fun listName(transport: Transport) = "${transport.id}.txt"

    private fun header(country: String?) = "# ${country ?: "unknown"}\n"

    private fun List<BridgeLine>.asText() = joinToString("\n", postfix = "\n") { it.raw }

    private companion object {
        const val MAP = "map.json"
    }
}
