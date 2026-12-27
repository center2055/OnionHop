package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.update.LatestVersion
import io.github.center2055.onionhop.net.WebRoute
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.Request

/** What the button that asks by hand has to say. */
enum class UpdateStatus { NOT_CONNECTED, READY, ASKING, ANSWERED, NO_ANSWER }

/**
 * Finds out through the running Tor whether there is a newer version of the app, because nobody else tells people who
 * have installed it by hand. It only reads a small file with a number and never downloads or installs anything.
 * [file] keeps the last answer, and its date is that of the last question.
 */
internal class UpdateCheck(private val file: TextFile, private val ownVersionCode: Int, scope: CoroutineScope) {
    private val _newer = MutableStateFlow<LatestVersion?>(null)

    /** Null as long as this app is the newest version that it knows of. */
    val newer: StateFlow<LatestVersion?> = _newer.asStateFlow()

    private val _status = MutableStateFlow(UpdateStatus.NOT_CONNECTED)
    val status: StateFlow<UpdateStatus> = _status.asStateFlow()

    init {
        scope.launch { _newer.compareAndSet(null, newerIn(file.read())) }
    }

    /** Asks right away. Does nothing without a connection, because the question only goes through Tor. */
    fun askNow() = _status.update { if (it == UpdateStatus.NOT_CONNECTED) it else UpdateStatus.ASKING }

    /**
     * Asks at most once a day by itself, and whenever the user wants. Goes on until the caller ends it, because a
     * connection can last for weeks. Never fails, and says nothing by itself if there is no answer.
     */
    suspend fun keepChecking(tor: WebRoute) {
        val age = System.currentTimeMillis() - file.savedAtMillis
        var pause = if (age in 0..<PAUSE_MILLIS) maxOf(PAUSE_MILLIS - age, HEAD_START_MILLIS) else HEAD_START_MILLIS
        _status.value = UpdateStatus.READY
        try {
            while (true) {
                withTimeoutOrNull(pause) { _status.first { it == UpdateStatus.ASKING } }
                val result = if (check(tor)) UpdateStatus.ANSWERED else UpdateStatus.NO_ANSWER
                // Without a question by hand nobody waits for a word.
                _status.compareAndSet(UpdateStatus.ASKING, result)
                pause = PAUSE_MILLIS
            }
        } finally {
            _status.value = UpdateStatus.NOT_CONNECTED
        }
    }

    /** Whether there was an answer. */
    private suspend fun check(tor: WebRoute): Boolean {
        val answer = LatestVersion.URLS.firstNotNullOfOrNull { ask(tor, it) }
        // No answer counts as well, or a missing file would be asked for with every connection.
        file.write(answer ?: file.read().orEmpty())
        if (answer != null) _newer.value = newerIn(answer)
        return answer != null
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

        /** For each address, while somebody may be watching the button. */
        const val REQUEST_LIMIT_MILLIS = 30_000L
        const val MAX_ANSWER_BYTES = 1_024L
    }
}
