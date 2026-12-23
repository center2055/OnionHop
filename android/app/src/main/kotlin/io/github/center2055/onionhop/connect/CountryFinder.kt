package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.smart.CountryChoice
import io.github.center2055.onionhop.core.smart.NetworkMemoryStore
import io.github.center2055.onionhop.core.smart.chooseCountry

/** Finds out which country to plan for. [setting] is what the user chose, or null. */
internal class CountryFinder(
    private val phone: Phone,
    private val memory: NetworkMemoryStore,
    private val setting: suspend () -> String?,
) {
    /** Null if nothing on this phone tells. */
    suspend fun find(): CountryChoice? {
        val now = System.currentTimeMillis()
        val signals = phone.countrySignals(setting(), memory.read().country(now))
        memory.update { it.withCountry(signals.reliable, now) }
        return chooseCountry(signals)
    }
}
