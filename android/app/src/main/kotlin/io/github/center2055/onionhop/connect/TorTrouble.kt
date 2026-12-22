package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.tor.TorEvent
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * Tells from Tor's events when a connection may be dead. Tor itself says so only in rare cases: when a bridge is
 * blocked, it goes on trying without a word. This sends nothing, and nothing happens here while no app uses Tor.
 *
 * Not safe for use from several threads at once.
 */
internal class TorTrouble {
    private val mutableExists = MutableStateFlow(false)
    val exists: StateFlow<Boolean> = mutableExists.asStateFlow()

    private var hasNoCircuits = false
    private var failedInARow = 0

    private var isUnanswered = false
    private var silentSeconds = 0
    private var secondsWithData = 0

    fun onEvent(event: TorEvent) {
        when (event) {
            is TorEvent.CircuitNotEstablished, TorEvent.NetworkLiveness(up = false), TorEvent.NotEnoughDirInfo ->
                hasNoCircuits = true
            TorEvent.CircuitEstablished -> circuitWorks()
            is TorEvent.CircuitChanged -> when {
                event.circuit.isComplete -> circuitWorks()
                // Some fail on every network, because Tor gives up the slowest ones on purpose.
                event.circuit.hasFailed && ++failedInARow >= FAILED_CIRCUITS -> hasNoCircuits = true
            }
            is TorEvent.Bandwidth -> onSecond(event)
            else -> Unit
        }
        mutableExists.value = hasNoCircuits || isUnanswered
    }

    /** Waits for new signs. */
    fun forget() {
        circuitWorks()
        dataArrived()
        mutableExists.value = false
    }

    private fun onSecond(data: TorEvent.Bandwidth) {
        if (data.read > 0) return dataArrived()
        if (data.written > 0) secondsWithData++
        if (secondsWithData > 0) silentSeconds++
        if (silentSeconds < SILENT_SECONDS) return
        // Closing old circuits also sends something that nobody answers, but only once.
        if (secondsWithData >= SECONDS_WITH_DATA) isUnanswered = true
        silentSeconds = 0
        secondsWithData = 0
    }

    private fun circuitWorks() {
        hasNoCircuits = false
        failedInARow = 0
    }

    private fun dataArrived() {
        isUnanswered = false
        silentSeconds = 0
        secondsWithData = 0
    }

    private companion object {
        const val FAILED_CIRCUITS = 3
        const val SILENT_SECONDS = 20
        const val SECONDS_WITH_DATA = 3
    }
}
