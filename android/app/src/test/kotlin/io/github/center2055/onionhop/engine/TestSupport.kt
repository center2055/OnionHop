package io.github.center2055.onionhop.engine

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Runs blocking test code without holding up the coroutine under test. */
suspend fun <T> withYield(block: () -> T): T = withContext(Dispatchers.IO) { block() }

suspend inline fun <reified E : Exception> failure(crossinline block: suspend () -> Unit): E {
    try {
        block()
    } catch (e: CancellationException) {
        throw e
    } catch (e: Exception) {
        if (e is E) return e
        throw e
    }
    throw AssertionError("Expected ${E::class.simpleName}")
}
