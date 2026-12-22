package io.github.center2055.onionhop.core.tor

import io.github.center2055.onionhop.core.Bootstrap
import io.github.center2055.onionhop.core.text.LogRedactor

sealed interface TorEvent {
    data class Bootstrapping(val bootstrap: Bootstrap) : TorEvent

    /** The clock of this phone is wrong. [seconds] is how far it is ahead, or null if Tor only named the reason. */
    data class ClockSkew(val seconds: Long?) : TorEvent
    data object CircuitEstablished : TorEvent
    data class CircuitNotEstablished(val reason: String?) : TorEvent
    data class NetworkLiveness(val up: Boolean) : TorEvent

    /** Tor was ready and cannot build circuits any more, for example because the exit country has no exit. */
    data object NotEnoughDirInfo : TorEvent

    /** Bytes within the last second. */
    data class Bandwidth(val read: Long, val written: Long) : TorEvent
    data class CircuitChanged(val circuit: Circuit) : TorEvent
}

object TorEvents {
    /** What to ask for with SETEVENTS so that every [TorEvent] can arrive. */
    const val SUBSCRIPTION = "STATUS_CLIENT STATUS_GENERAL CIRC BW NETWORK_LIVENESS"

    private const val CLOCK_SKEW = "CLOCK_SKEW"

    /** One line of Tor can mean two things: a bootstrap warning may also say that the clock is wrong. */
    fun parse(message: ControlMessage): List<TorEvent> {
        val line = message.parts.firstOrNull()?.text ?: return emptyList()
        val rest = line.substringAfter(' ', "")
        return when (line.substringBefore(' ')) {
            "STATUS_CLIENT" -> clientStatus(rest)
            "STATUS_GENERAL" -> generalStatus(rest)
            "NETWORK_LIVENESS" -> listOf(TorEvent.NetworkLiveness(rest == "UP"))
            "BW" -> listOfNotNull(bandwidth(rest))
            "CIRC" -> listOfNotNull(Circuit.parse(rest)?.let(TorEvent::CircuitChanged))
            else -> emptyList()
        }
    }

    /** Also reads the answer to GETINFO status/bootstrap-phase, which has the same form. */
    fun clientStatus(text: String): List<TorEvent> {
        val words = ControlText.words(text)
        return when (words.plain.getOrNull(1)) {
            "BOOTSTRAP" -> bootstrap(words.named)
            "CIRCUIT_ESTABLISHED" -> listOf(TorEvent.CircuitEstablished)
            "CIRCUIT_NOT_ESTABLISHED" -> listOf(TorEvent.CircuitNotEstablished(words.named["REASON"]))
            "NOT_ENOUGH_DIR_INFO" -> listOf(TorEvent.NotEnoughDirInfo)
            else -> emptyList()
        }
    }

    private fun generalStatus(text: String): List<TorEvent> {
        val words = ControlText.words(text)
        if (words.plain.getOrNull(1) != CLOCK_SKEW) return emptyList()
        return listOf(TorEvent.ClockSkew(words.named["SKEW"]?.toLongOrNull()))
    }

    private fun bootstrap(named: Map<String, String>): List<TorEvent> {
        val percent = named["PROGRESS"]?.toIntOrNull()?.coerceIn(0, 100) ?: return emptyList()
        val reason = named["REASON"]
        val event = TorEvent.Bootstrapping(
            Bootstrap(
                percent = percent,
                tag = named["TAG"].orEmpty(),
                summary = named["SUMMARY"].orEmpty(),
                warning = named["WARNING"]?.let(LogRedactor::redact),
                reason = reason,
            ),
        )
        return if (reason == CLOCK_SKEW) listOf(event, TorEvent.ClockSkew(null)) else listOf(event)
    }

    private fun bandwidth(text: String): TorEvent.Bandwidth? {
        val (read, written) = text.split(' ').mapNotNull(String::toLongOrNull).takeIf { it.size >= 2 } ?: return null
        return TorEvent.Bandwidth(read, written)
    }
}
