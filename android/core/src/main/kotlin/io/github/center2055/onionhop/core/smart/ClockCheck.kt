package io.github.center2055.onionhop.core.smart

import java.time.DateTimeException
import java.time.Instant
import java.time.format.DateTimeFormatter
import kotlin.time.Duration
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/** obfs4 bridges accept one hour of error. A clock set one hour off by hand is close enough to that to say so. */
private val CLOCK_TOLERANCE = 50.minutes

/**
 * How far the device's clock is ahead of a server's (negative: behind), or null if it is right or cannot be judged.
 * [date] and [age] are the HTTP headers of those names; a cache keeps the old date and adds the age in seconds.
 */
fun clockError(date: String?, age: String?, deviceMillis: Long): Duration? {
    val answeredAt = try {
        Instant.from(DateTimeFormatter.RFC_1123_DATE_TIME.parse(date ?: return null)).toEpochMilli()
    } catch (_: DateTimeException) {
        return null
    }
    val inCache = age?.trim()?.toLongOrNull() ?: 0
    val error = (deviceMillis - answeredAt).milliseconds - inCache.seconds
    return error.takeIf { it.absoluteValue > CLOCK_TOLERANCE }
}
