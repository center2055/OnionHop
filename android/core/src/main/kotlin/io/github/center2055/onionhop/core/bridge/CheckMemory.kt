package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.BridgeLine
import java.security.MessageDigest
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

private val JSON = Json { ignoreUnknownKeys = true }

/**
 * What the last check of each of the user's bridges said. Immutable: every change returns a new memory. It knows the
 * bridges only by a hash, so that its file is not one more place with their addresses.
 */
@Serializable
data class CheckMemory(private val entries: Map<String, LastCheck> = emptyMap()) {
    /** Null if the bridge was never checked, or changed since then. */
    fun of(bridge: BridgeLine): LastCheck? = entries[keyOf(bridge)]

    fun with(checks: Map<BridgeLine, LastCheck>): CheckMemory = CheckMemory(entries + checks.mapKeys { keyOf(it.key) })

    /** Forgets all other bridges. */
    fun onlyFor(bridges: List<BridgeLine>): CheckMemory {
        val keys = bridges.mapTo(HashSet(), ::keyOf)
        return CheckMemory(entries.filterKeys(keys::contains))
    }

    fun toJson(): String = JSON.encodeToString(this)

    companion object {
        /** Reads what [toJson] wrote. A damaged file means that nothing was checked, never an error. */
        fun fromJson(text: String): CheckMemory = try {
            JSON.decodeFromString(text)
        } catch (_: IllegalArgumentException) {
            CheckMemory()
        }
    }
}

/** [millis] is null if the bridge did not answer, and for those that are only reached through large websites. */
@Serializable
data class LastCheck(val atMillis: Long, val answered: Boolean, val millis: Long? = null)

private fun keyOf(bridge: BridgeLine): String = MessageDigest.getInstance("SHA-256")
    .digest(bridgeIdentity(bridge).encodeToByteArray())
    .joinToString("") { "%02x".format(it) }
