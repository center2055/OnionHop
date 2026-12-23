package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.ui.home.RouteStep.Role
import org.junit.Assert.assertEquals
import org.junit.Test

class RouteStepTest {
    private val route = listOf(RouteHop("a", "de"), RouteHop("b", "fr"), RouteHop("c", null))

    @Test
    fun `each relay has its role`() = assertEquals(
        listOf(RouteStep(Role.FIRST, "de"), RouteStep(Role.MIDDLE, "fr"), RouteStep(Role.EXIT, null)),
        routeSteps(route, Transport.DIRECT),
    )

    @Test
    fun `with every other way the first one is a bridge`() =
        assertEquals(Role.BRIDGE, routeSteps(route, Transport.SNOWFLAKE).first().role)

    @Test
    fun `without a route there are no steps`() =
        assertEquals(emptyList<RouteStep>(), routeSteps(emptyList(), Transport.DIRECT))
}
