package io.github.center2055.onionhop.core.tor

/** What Tor's percent means to a person. [from] is the first percent of the stage. */
enum class BootstrapStage(val from: Int) {
    STARTING(0),
    STARTING_BRIDGE_PROGRAM(1),
    CONNECTING_TO_PROXY(3),
    CONNECTING(5),
    REACHED(10),
    HANDSHAKE(14),
    SECURE_CONNECTION(20),
    LOADING_NETWORK_LIST(25),
    LOADING_RELAYS(45),
    BUILDING_CIRCUITS(75),
    DONE(100),
    ;

    companion object {
        fun of(percent: Int): BootstrapStage = entries.lastOrNull { percent >= it.from } ?: STARTING
    }
}
