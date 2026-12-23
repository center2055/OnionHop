package io.github.center2055.onionhop.ui.home

import androidx.annotation.StringRes
import io.github.center2055.onionhop.R
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop

/** One relay on the way from the phone to the internet. Tor does not tell in which [country] a bridge is. */
internal data class RouteStep(val role: Role, val country: String?) {
    enum class Role(@StringRes val label: Int) {
        BRIDGE(R.string.home_route_bridge),
        FIRST(R.string.home_route_first),
        MIDDLE(R.string.home_route_middle),
        EXIT(R.string.home_route_exit),
    }
}

internal fun routeSteps(route: List<RouteHop>, transport: Transport): List<RouteStep> = route.mapIndexed { index, hop ->
    val role = when (index) {
        0 -> if (transport == Transport.DIRECT) RouteStep.Role.FIRST else RouteStep.Role.BRIDGE
        route.lastIndex -> RouteStep.Role.EXIT
        else -> RouteStep.Role.MIDDLE
    }
    RouteStep(role, hop.countryCode)
}
