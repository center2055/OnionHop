package io.github.center2055.onionhop.core.smart

import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive

/**
 * The result of [block], or null if it failed. A timeout inside [block] is a CancellationException too, but only the
 * caller's own cancellation goes through: the two must never be mixed up (#65).
 */
internal suspend inline fun <T> nullOnFailure(block: () -> T): T? = try {
    block()
} catch (_: Exception) {
    currentCoroutineContext().ensureActive()
    null
}
