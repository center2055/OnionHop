package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.net.WebRoute
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.Request

/**
 * Finds out through the running Tor whether there is a newer version of the app, because nobody else tells people who
 * have installed it by hand. It only reads a small file with a number and never downloads or installs anything.
 * [file] keeps the last answer, and its date is that of the last question.
 */
internal class UpdateCheck(private val file: TextFile, private val ownVersionCode: Int, scope: CoroutineScope) {
    private val _newer = MutableStateFlow<LatestVersion?>(null)

    /** Null as long as this app is the newest version that it knows of. */
    val newer: StateFlow<LatestVersion?> = _newer.asStateFlow()

    init {
        scope.launch { _newer.compareAndSet(null, newerIn(file.read())) }
    }

    /**
     * Asks at most once a day. Goes on until the caller ends it, because a connection can last for weeks. Never fails,
     * and says nothing if there is no answer.
     */
    suspend fun keepChecking(tor: WebRoute) {
        val age = System.currentTimeMillis() - file.savedAtMillis
        delay(if (age in 0..<PAUSE_MILLIS) maxOf(PAUSE_MILLIS - age, HEAD_START_MILLIS) else HEAD_START_MILLIS)
        while (true) {
            check(tor)
            delay(PAUSE_MILLIS)
        }
    }

    private suspend fun check(tor: WebRoute) {
        val answer = LatestVersion.URLS.firstNotNullOfOrNull { ask(tor, it) }
        // No answer counts as well, or a missing file would be asked for with every connection.
        file.write(answer ?: file.read().orEmpty())
        if (answer != null) _newer.value = newerIn(answer)
    }

    /** Null if it failed, took too long or got something else than a version. */
    private suspend fun ask(tor: WebRoute, url: String): String? = try {
        withTimeoutOrNull(REQUEST_LIMIT_MILLIS) {
            tor.fetch(Request.Builder().url(url).build(), MAX_ANSWER_BYTES).text
        }?.takeIf { LatestVersion.parse(it) != null }
    } catch (_: Exception) {
        currentCoroutineContext().ensureActive()
        null
    }

    private fun newerIn(answer: String?): LatestVersion? =
        answer?.let(LatestVersion::parse)?.takeIf { it.versionCode > ownVersionCode }

    private companion object {
        const val PAUSE_MILLIS = 24 * 60 * 60 * 1_000L

        /** The first websites that the user opens go first. */
        const val HEAD_START_MILLIS = 30_000L
        const val REQUEST_LIMIT_MILLIS = 60_000L
        const val MAX_ANSWER_BYTES = 1_024L
    }
}
