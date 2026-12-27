package io.github.center2055.onionhop.core.bridge

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.map.Collector
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/** The messages name the file and the line number only, because CI logs are public. */
class BridgeAssetsTest {
    private fun linesOf(file: String): List<BridgeLine> {
        val checks = checkPastedText(asset(file))
        val broken = checks.withIndex().filter { it.value.check !is BridgeCheck.Valid }.map { it.index + 1 }
        assertEquals("unusable lines in $file", emptyList<Int>(), broken)
        val lines = readBridgeList(asset(file))
        assertEquals("repeated lines in $file", checks.size, lines.size)
        return lines
    }

    @Test
    fun `every snapshot line is usable`() {
        for (transport in Collector.TRANSPORTS) {
            val lines = linesOf("${transport.id}.txt")
            assertTrue("${transport.id}: ${lines.size} lines", lines.size in 20..60)
            assertTrue(lines.all { it.transport == transport })
        }
    }

    @Test
    fun `every built-in line is usable and all pluggable transports are there`() {
        val transports = linesOf("builtin.txt").map { it.transport }.toSet()
        assertEquals(Transport.entries.filter { it.isPluggable }.toSet(), transports)
    }

    @Test
    fun `every line of the map is usable`() {
        val lines = mapLines()
        assertTrue(lines.isNotEmpty())
        lines.forEachIndexed { index, line ->
            assertTrue("map.json, line $index", BridgeValidator.check(line) is BridgeCheck.Valid)
        }
    }

    @Test
    fun `China's lines over Amazon SQS stay untouched`() {
        val lines = mapLines().filter { "sqsqueue=" in it }
        assertEquals(2, lines.size)
        for (text in lines) {
            val line = valid(text)
            assertEquals(text.split(Regex(" +")).joinToString(" "), line.raw)
            assertEquals(501, torArgumentBytes(line.args.map { (key, value) -> "$key=$value" }))
            assertEquals(line, line.withoutFronts(line.contactHosts().toSet()))
        }
    }

    private fun mapLines(): List<String> = Json.parseToJsonElement(asset("map.json")).jsonObject.values
        .flatMap { country -> country.jsonObject.getValue("settings").jsonArray }
        .flatMap(::bridgeStrings)

    private fun bridgeStrings(setting: JsonElement): List<String> =
        setting.jsonObject.getValue("bridges").jsonObject["bridge_strings"]?.jsonArray.orEmpty().map { it.jsonPrimitive.content }
}
