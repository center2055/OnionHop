package io.github.center2055.onionhop.ui

import io.github.center2055.onionhop.connect.BridgeAnswer
import io.github.center2055.onionhop.engine.RouteHop
import io.github.center2055.onionhop.vpn.TrafficReading

/** What the user can do about the connection, which answers with a new `ConnectionState`, and what can be asked. */
interface ConnectionActions {
    /**
     * Asks for the VPN permission first if the mode needs one and it is missing. Proxy-only never asks. While
     * connecting this only ends a pause between two tries.
     */
    fun connect()

    /** Also ends an attempt to connect. */
    fun disconnect()

    /** Connects again with the current settings. Nothing gets past Tor meanwhile. Does nothing without a connection. */
    fun reconnect()

    fun newIdentity()

    /** The route to the exit that the state names, or if it names none, the newest one. Empty while there is none. */
    suspend fun route(): List<RouteHop>

    /** What the apps have moved through this connection. */
    suspend fun traffic(): TrafficReading

    /** The country in the settings, or else where the phone seems to be. Two capital letters, null if unknown. */
    suspend fun likelyCountry(): String?

    /** Asks Tor for new bridges, which also works without a connection. Takes up to half a minute. */
    suspend fun askForBridges(): BridgeAnswer
}
