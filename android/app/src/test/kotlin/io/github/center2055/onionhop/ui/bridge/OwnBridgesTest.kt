package io.github.center2055.onionhop.ui.bridge

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.BridgeProblem
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.core.bridge.without
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.ownBridgeLines
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

private const val ID = "0123456789012345678901234567890123456789"
private val CERT = "A".repeat(70)
internal val OBFS4 = "obfs4 192.0.2.1:443 $ID cert=$CERT iat-mode=0"
private val OTHER = "obfs4 192.0.2.2:443 $ID cert=$CERT iat-mode=0"
private const val WEBTUNNEL = "webtunnel [2001:db8::1]:443 $ID url=https://example.com/path ver=0.0.3"

class OwnBridgesTest {
    private val two = Settings().withAddedBridges("$OBFS4\n$WEBTUNNEL")

    private fun Settings.places() = ownBridgeLines().map { it.place }

    @Test
    fun `adds the usable lines and turns them on`() {
        val settings = Settings().withAddedBridges("# from a friend\nBridge $OBFS4\nhello\n\n$WEBTUNNEL")
        assertEquals("$OBFS4\n$WEBTUNNEL", settings.ownBridges)
        assertTrue(settings.useOwnBridges)
    }

    @Test
    fun `takes the good bridges out of a QR code and leaves the damaged line`() {
        val text = "\n['$OBFS4', 'obfs4 192.0.2.1 $ID', '$WEBTUNNEL']"
        assertEquals("$OBFS4\n$WEBTUNNEL", Settings().withAddedBridges(text).ownBridges)
        assertEquals(listOf("obfs4 192.0.2.1 $ID"), rejectedLines(text).map { it.text })
    }

    @Test
    fun `text without a new bridge changes nothing`() {
        val turnedOff = two.copy(useOwnBridges = false)
        assertEquals(turnedOff, turnedOff.withAddedBridges("hello\n$OBFS4"))
    }

    @Test
    fun `a changed bridge keeps its place`() {
        val settings = two.withReplacedBridge(two.ownBridgeLines().first(), OTHER)
        assertEquals(listOf("192.0.2.2:443", "example.com"), settings.places())
    }

    @Test
    fun `without the last bridge own bridges are turned off`() {
        val one = two.withoutBridges(listOf(two.ownBridgeLines().first()))
        assertEquals(listOf("example.com"), one.places())
        assertTrue(one.useOwnBridges)
        assertFalse(one.withoutBridges(one.ownBridgeLines()).useOwnBridges)
    }

    @Test
    fun `several bridges can be deleted at once`() {
        val three = two.withAddedBridges(OTHER)
        val rest = three.withoutBridges(three.ownBridgeLines().take(2))
        assertEquals(listOf("192.0.2.2:443"), rest.places())
        assertTrue(rest.useOwnBridges)
        assertEquals(three, three.withoutBridges(emptyList()))
    }

    @Test
    fun `bridges from a scan are added like pasted ones`() {
        val found = readBridgeList("$OBFS4\n$WEBTUNNEL")
        val turnedOff = Settings().withAddedBridges(OBFS4).copy(useOwnBridges = false)
        assertEquals(found.drop(1), found.without(turnedOff.ownBridgeLines()))
        val settings = turnedOff.withAddedBridges(found.joinToString("\n") { it.raw })
        assertEquals(found, settings.ownBridgeLines())
        assertTrue(settings.useOwnBridges)
        assertEquals(emptyList<BridgeLine>(), found.without(settings.ownBridgeLines()))
    }

    @Test
    fun `says for every bad line what is wrong`() {
        val text = "hello\n$OBFS4\n\nobfs4 192.0.2.1 $ID cert=$CERT\n$WEBTUNNEL\n192.0.2.3:443 $ID"
        assertEquals(
            listOf(1 to BridgeProblem.NOT_A_BRIDGE, 3 to BridgeProblem.ADDRESS, 5 to BridgeProblem.PLAIN_BRIDGE),
            rejectedLines(text).map { it.number to it.problem },
        )
    }

    @Test
    fun `every problem has its own sentence`() {
        assertEquals(BridgeProblem.entries.size, BridgeProblem.entries.map { it.reason }.toSet().size)
    }
}
