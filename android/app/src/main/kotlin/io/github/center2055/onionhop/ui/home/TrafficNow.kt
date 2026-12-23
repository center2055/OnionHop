package io.github.center2055.onionhop.ui.home

import androidx.compose.runtime.Composable
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import io.github.center2055.onionhop.ui.ConnectionActions
import io.github.center2055.onionhop.vpn.Traffic
import io.github.center2055.onionhop.vpn.TrafficReading
import kotlinx.coroutines.delay

private const val REFRESH_MILLIS = 1_000L

/** Over this time the speed is an average, so that it does not jump about. */
private const val WINDOW_MILLIS = 3_500L

/** How fast it is, in bytes [perSecond], and how much it was in [total]. */
internal data class TrafficNow(
    val perSecond: Traffic = Traffic.None,
    val total: Traffic = Traffic.None,
    val atMillis: Long = 0,
)

/** Makes speeds out of the readings of the last seconds. */
internal class TrafficSpeed {
    private val readings = ArrayDeque<TrafficReading>()

    fun add(reading: TrafficReading): TrafficNow {
        val total = reading.total
        // Smaller than before: this is another connection.
        readings.removeAll {
            it.atMillis < reading.atMillis - WINDOW_MILLIS ||
                it.total.sent > total.sent || it.total.received > total.received
        }
        readings += reading
        val first = readings.first()
        val millis = (reading.atMillis - first.atMillis).coerceAtLeast(1)
        val perSecond = Traffic(
            sent = (total.sent - first.total.sent) * 1_000 / millis,
            received = (total.received - first.total.received) * 1_000 / millis,
        )
        return TrafficNow(perSecond, total, reading.atMillis)
    }
}

/** Asks only while somebody is looking. A function, so that only what shows the numbers is drawn again every second. */
@Composable
internal fun currentTraffic(isConnected: Boolean, actions: ConnectionActions): () -> TrafficNow {
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    val traffic = produceState(TrafficNow(), isConnected) {
        value = TrafficNow()
        if (!isConnected) return@produceState
        val speed = TrafficSpeed()
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) {
                value = speed.add(actions.traffic())
                delay(REFRESH_MILLIS)
            }
        }
    }
    return remember(traffic) { { traffic.value } }
}
