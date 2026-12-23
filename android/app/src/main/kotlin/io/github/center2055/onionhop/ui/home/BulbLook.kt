package io.github.center2055.onionhop.ui.home

import androidx.compose.ui.util.lerp
import io.github.center2055.onionhop.ConnectionState

internal enum class BulbTone { ACTIVE, VERIFIED, HOLD, FAILED }

/** Movement that goes on for as long as the state does. */
internal enum class BulbMotion { STILL, VERIFYING, HOLDING }

/** [percent] (0..100) fills the layers, [route] (0..1) draws the line from the phone to the internet. */
internal data class BulbLook(
    val percent: Float,
    val route: Float,
    val tone: BulbTone = BulbTone.ACTIVE,
    val motion: BulbMotion = BulbMotion.STILL,
)

/** The percent at which Tor has reached its first relay, loaded the relay list and built a route. */
internal val LAYERS_FULL_AT = floatArrayOf(15f, 75f, 100f)

/** Where the three relays lie on the line. */
internal val HOPS = floatArrayOf(0.194f, 0.503f, 0.772f)

/** The line has left the last layer, but does not reach the internet yet. */
private const val ROUTE_VERIFYING = 0.86f

/** The line stops before the first layer: nothing gets out. */
private const val ROUTE_BLOCKED = 0.1f
private const val ROUTE_START = 0.06f

private val Rest = BulbLook(percent = 0f, route = 0f)
private val Blocked = BulbLook(LAYERS_FULL_AT[0], ROUTE_BLOCKED, BulbTone.HOLD)

internal fun bulbLook(state: ConnectionState): BulbLook = when (state) {
    ConnectionState.Off, ConnectionState.NeedsPermission, ConnectionState.Disconnecting -> Rest
    is ConnectionState.Preparing -> Rest
    is ConnectionState.Connecting -> progress(state.bootstrap.percent, BulbTone.ACTIVE)
    is ConnectionState.Checking -> BulbLook(100f, ROUTE_VERIFYING, motion = BulbMotion.VERIFYING)
    is ConnectionState.Connected if state.namesBlocked -> Blocked
    is ConnectionState.Connected -> BulbLook(100f, 1f, BulbTone.VERIFIED)
    is ConnectionState.Reconnecting -> Blocked.copy(motion = BulbMotion.HOLDING)
    is ConnectionState.NoInternet -> if (state.holdsTraffic) Blocked else Rest
    is ConnectionState.Failed -> progress(state.furthestPercent, BulbTone.FAILED)
}

private fun progress(percent: Int, tone: BulbTone) = BulbLook(percent.toFloat(), routeAt(percent.toFloat()), tone)

/** The line reaches each relay when the layer that stands for it is full. */
internal fun routeAt(percent: Float): Float {
    val (first, second, third) = LAYERS_FULL_AT
    return when {
        percent <= 0f -> 0f
        percent < first -> lerp(ROUTE_START, HOPS[0], percent / first)
        percent < second -> lerp(HOPS[0], HOPS[1], (percent - first) / (second - first))
        else -> lerp(HOPS[1], HOPS[2], ((percent - second) / (third - second)).coerceAtMost(1f))
    }
}

/** How much of a layer (0 is the outer one) is filled. */
internal fun layerFill(layer: Int, percent: Float): Float {
    val emptyUntil = if (layer == 0) 0f else LAYERS_FULL_AT[layer - 1]
    return ((percent - emptyUntil) / (LAYERS_FULL_AT[layer] - emptyUntil)).coerceIn(0f, 1f)
}
