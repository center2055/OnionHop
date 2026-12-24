package io.github.center2055.onionhop.ui.bridge

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.BridgeProblem
import io.github.center2055.onionhop.core.bridge.readBridgeList
import io.github.center2055.onionhop.core.bridge.without
import io.github.center2055.onionhop.settings.Settings
import io.github.center2055.onionhop.settings.chosenBridgeLines
import io.github.center2055.onionhop.settings.connectChoices
import io.github.center2055.onionhop.settings.ownBridgeLines
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

private const val ID = "0123456789012345678901234567890123456789"
private val CERT = "A".repeat(70)
internal val OBFS4 = "obfs4 192.0.2.1:443 $ID cert=$CERT iat-mode=0"
private val OTHER = "obfs4 192.0.2.2:443 $ID cert=$CERT iat-mode=0"
private const val VANILLA = "192.0.2.7:9001 $ID"
private const val WEBTUNNEL = "webtunnel [2001:db8::1]:443 $ID url=https://example.com/path ver=0.0.3"

class OwnBridgesTest {
    private val two = Settings().withAddedBridges("$OBFS4\n$WEBTUNNEL")

    private val none = emptyList<BridgeLine>()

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
    fun `adds vanilla bridges with and without their name`() {
        val settings = Settings().withAddedBridges("Bridge $VANILLA\n$OBFS4\nvanilla $VANILLA\nvanilla 192.0.2.8:443 $ID")
        assertEquals("$VANILLA\n$OBFS4\n192.0.2.8:443 $ID", settings.ownBridges)
        assertEquals(listOf("192.0.2.7:9001", "192.0.2.1:443", "192.0.2.8:443"), settings.places())
        val changed = settings.withReplacedBridge(settings.ownBridgeLines().first(), "vanilla 192.0.2.9:9001 $ID")
        assertEquals(listOf("192.0.2.9:9001", "192.0.2.1:443", "192.0.2.8:443"), changed.places())
    }

    @Test
    fun `the arguments of a torn line harm neither the list nor become a vanilla bridge`() {
        val settings = Settings().withAddedBridges(VANILLA)
        assertEquals(settings, settings.withAddedBridges("cert=$CERT iat-mode=0"))
        val torn = "192.0.2.8:443 $ID\ncert=$CERT iat-mode=0"
        assertEquals(settings, settings.withAddedBridges(torn))
        assertEquals(torn, rejectedLines(torn).joinToString("\n") { it.text })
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
    fun `picking a bridge turns own bridges on`() {
        val second = two.ownBridgeLines().last()
        val picked = two.copy(useOwnBridges = false).withToggledBridge(second)
        assertTrue(picked.useOwnBridges)
        assertEquals(listOf(second), picked.chosenBridgeLines())
        assertEquals(none, picked.withChosenBridges(emptyList()).chosenBridgeLines())
    }

    @Test
    fun `several bridges can be picked, and without any all are used`() {
        val three = two.withAddedBridges(OTHER)
        val (first, second, third) = three.ownBridgeLines()
        val picked = three.withToggledBridge(third).withToggledBridge(first)
        assertEquals(listOf(first, third), picked.chosenBridgeLines())
        assertEquals(listOf(first, third), picked.connectChoices().ownBridges)

        val rest = picked.withToggledBridge(first).withToggledBridge(third)
        assertEquals(none, rest.chosenBridgeLines())
        assertEquals(listOf(first, second, third), rest.connectChoices().ownBridges)
    }

    @Test
    fun `while own bridges are off a tap starts a new choice`() {
        val (first, second) = two.ownBridgeLines()
        val off = two.withToggledBridge(first).copy(useOwnBridges = false)
        assertEquals(listOf(second), off.withToggledBridge(second).chosenBridgeLines())
        assertEquals("it did not look picked", listOf(first), off.withToggledBridge(first).chosenBridgeLines())
    }

    @Test
    fun `the picked bridge stays picked when it or another one changes`() {
        val (first, second) = two.ownBridgeLines()
        val picked = two.withChosenBridges(listOf(first))
        assertEquals("192.0.2.2:443", picked.withReplacedBridge(first, OTHER).chosenBridgeLines().single().place)
        assertEquals("both are picked", 2, picked.withReplacedBridge(first, "$OBFS4\n$OTHER").chosenBridgeLines().size)
        val three = picked.withReplacedBridge(second, "$WEBTUNNEL\n$OTHER")
        assertEquals(3, three.ownBridgeLines().size)
        assertEquals(listOf(first), three.chosenBridgeLines())
        assertEquals(listOf(first), three.withoutBridges(listOf(second)).chosenBridgeLines())
    }

    @Test
    fun `all bridges are used again when the picked one is deleted, and new ones are picked too`() {
        val three = two.withAddedBridges(OTHER)
        val picked = three.withChosenBridges(three.ownBridgeLines().take(1))
        assertEquals(emptySet<String>(), picked.withoutBridges(three.ownBridgeLines().take(1)).chosenBridges)
        val fourth = OBFS4.replace("192.0.2.1:", "192.0.2.4:")
        assertEquals(listOf("192.0.2.1:443", "192.0.2.4:443"), picked.withAddedBridges(fourth).chosenBridgeLines().map { it.place })
        assertEquals("all are in use", emptySet<String>(), three.withAddedBridges(fourth).chosenBridges)
        assertEquals("nothing new", picked, picked.withAddedBridges(OTHER))
    }

    @Test
    fun `undo brings a deleted bridge back but keeps what was picked since`() {
        val three = two.withAddedBridges(OTHER)
        val (first, _, third) = three.ownBridgeLines()
        val before = three.withChosenBridges(listOf(first))
        val without = before.withoutBridges(listOf(first))
        assertEquals(before, without.withRestoredBridges(before, listOf(first), lostChoices = setOf(first.raw)))

        val picked = without.withChosenBridges(listOf(third)).withRestoredBridges(before, listOf(first), lostChoices = emptySet())
        assertEquals(three.ownBridgeLines(), picked.ownBridgeLines())
        assertEquals(listOf(third), picked.chosenBridgeLines())

        val several = three.withChosenBridges(listOf(first, third))
        val lost = several.withoutBridges(listOf(first)).withRestoredBridges(several, listOf(first), setOf(first.raw))
        assertEquals("the other one stays picked", several, lost)
    }

    @Test
    fun `undo keeps what was added or changed since`() {
        val (first, second) = two.ownBridgeLines()
        val before = two.withChosenBridges(listOf(second))
        val without = before.withoutBridges(listOf(first))

        val added = without.withAddedBridges(OTHER).withRestoredBridges(before, listOf(first), lostChoices = emptySet())
        assertEquals(two.withAddedBridges(OTHER).ownBridgeLines(), added.ownBridgeLines())
        assertEquals("the new one is in use too", setOf(second.raw) + readBridgeList(OTHER).map { it.raw }, added.chosenBridges)

        val changed = without.withReplacedBridge(second, OTHER).withRestoredBridges(before, listOf(first), lostChoices = emptySet())
        assertEquals(listOf(first) + readBridgeList(OTHER), changed.ownBridgeLines())
        assertEquals(readBridgeList(OTHER), changed.chosenBridgeLines())
    }

    @Test
    fun `undo brings the picked bridge back even if another was changed since`() {
        val (first, second) = two.ownBridgeLines()
        val before = two.withChosenBridges(listOf(second))
        val back = before.withoutBridges(listOf(second)).withReplacedBridge(first, OTHER)
            .withRestoredBridges(before, listOf(second), lostChoices = setOf(second.raw))
        assertEquals(listOf(second), back.chosenBridgeLines())
        assertEquals(readBridgeList(OTHER) + second, back.ownBridgeLines().sortedBy { it == second })
    }

    @Test
    fun `two deletions can both be undone`() {
        val (first, second) = two.ownBridgeLines()
        val withoutFirst = two.withoutBridges(listOf(first))
        val none = withoutFirst.withoutBridges(listOf(second))
        assertEquals(false, none.useOwnBridges)
        val back = none.withRestoredBridges(two, listOf(first), lostChoices = setOf(second.raw))
            .withRestoredBridges(withoutFirst, listOf(second), lostChoices = setOf(second.raw))
        assertEquals("the second was picked", listOf(second), back.chosenBridgeLines())
        assertEquals(two.ownBridgeLines().toSet(), back.ownBridgeLines().toSet())
        assertEquals(two.useOwnBridges, back.useOwnBridges)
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
        val text = "hello\n$OBFS4\n\nobfs4 192.0.2.1 $ID cert=$CERT\n$WEBTUNNEL\n192.0.2.3:443"
        assertEquals(
            listOf(1 to BridgeProblem.NOT_A_BRIDGE, 3 to BridgeProblem.ADDRESS, 5 to BridgeProblem.FINGERPRINT),
            rejectedLines(text).map { it.number to it.problem },
        )
    }

    @Test
    fun `every problem has its own sentence`() {
        assertEquals(BridgeProblem.entries.size, BridgeProblem.entries.map { it.reason }.toSet().size)
    }
}
