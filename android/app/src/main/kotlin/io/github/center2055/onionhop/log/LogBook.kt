package io.github.center2055.onionhop.log

import io.github.center2055.onionhop.core.text.LogRedactor
import java.time.Instant
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

data class LogLine(val time: Instant, val text: String)

/** The newest [capacity] lines, in memory only. People share them in public, so nothing gets in unredacted. */
class LogBook(private val capacity: Int = 6_000, private val now: () -> Instant = Instant::now) {
    private val _lines = MutableStateFlow(emptyList<LogLine>())

    /** Oldest first. */
    val lines: StateFlow<List<LogLine>> = _lines.asStateFlow()

    /** Returns the line as it was kept. May be called from any thread. */
    fun add(text: String): LogLine {
        val line = LogLine(now(), LogRedactor.redact(text))
        _lines.update { it.takeLast(capacity - 1) + line }
        return line
    }

    fun clear() {
        _lines.value = emptyList()
    }
}
