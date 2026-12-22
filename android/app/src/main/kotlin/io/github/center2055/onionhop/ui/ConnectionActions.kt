package io.github.center2055.onionhop.ui

/** What the user can do about the connection. The answer to every call is a new `ConnectionState`. */
interface ConnectionActions {
    /** Asks for the VPN permission first if it is missing. While connecting this only ends a pause between two tries. */
    fun connect()

    /** Also ends an attempt to connect. */
    fun disconnect()

    /** Connects again with the current settings. Nothing gets past Tor meanwhile. Does nothing without a connection. */
    fun reconnect()

    fun newIdentity()
}
