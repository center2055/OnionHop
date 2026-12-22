package io.github.center2055.onionhop.ui.logs

import android.os.Build
import io.github.center2055.onionhop.BuildConfig
import io.github.center2055.onionhop.log.LogLine
import java.time.ZoneId
import java.time.format.DateTimeFormatter

/** Android refuses to pass more than about a megabyte to another app, and a character takes two bytes. */
private const val MAX_SHARED_CHARACTERS = 200_000

private val TIME = DateTimeFormatter.ofPattern("HH:mm:ss")

internal fun LogLine.shown(zone: ZoneId): String = "${TIME.format(time.atZone(zone))} $text"

/** The log for copying and sharing: the newest lines that fit, below a line about the app. In English, like the log. */
internal fun logText(lines: List<LogLine>, zone: ZoneId, header: String, maxCharacters: Int = MAX_SHARED_CHARACTERS): String {
    var space = maxCharacters - header.length
    val newest = lines.asReversed().asSequence()
        .map { it.shown(zone) }
        .takeWhile { line ->
            space -= line.length + 1
            space >= 0
        }
        .toList().asReversed()
    return (listOf(header) + newest).joinToString("\n")
}

/** What helps to understand a problem. Not the model of the phone, which says more about its owner. */
internal fun logHeader(): String =
    "OnionHop ${BuildConfig.VERSION_NAME}, Android ${Build.VERSION.RELEASE}, ${Build.SUPPORTED_ABIS.firstOrNull()}"
