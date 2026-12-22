package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.smart.CountryChoice
import io.github.center2055.onionhop.core.smart.NetworkMemoryStore
import io.github.center2055.onionhop.core.smart.chooseCountry

/** Finds out which country Smart Connect should plan for, without asking anybody outside this phone. */
internal class CountryFinder(private val phone: Phone, private val memory: NetworkMemoryStore) {
    /** [setting] is what the user chose; null looks at the phone. */
    suspend fun find(setting: String?): CountryChoice? {
        val now = System.currentTimeMillis()
        val signals = phone.countrySignals(setting, memory.read().country(now))
        memory.update { it.withCountry(signals.reliable, now) }
        return chooseCountry(signals)
    }
}
