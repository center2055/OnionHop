package io.github.center2055.onionhop.core.bridge

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** Text from Tor's QR codes, whole and damaged. */
class BridgeListTest {
    private val first = obfs4("1.2.3.4:443")
    private val second = obfs4("[2001:db8::1]:443")
    private val web = webtunnel("[2001:db8::2]:443", "https://a.example/x,y")

    private fun problems(text: String) = checkPastedText(text).map { (it.check as? BridgeCheck.Invalid)?.problem }

    @Test
    fun `reads the list of a QR code`() {
        assertEquals(listOf(valid(first)), readBridgeList("['$first']"))
        assertEquals(listOf(valid(first), valid(second), valid(web)), readBridgeList("['$first', '$second', '$web']"))
    }

    @Test
    fun `reads other quotes and blanks`() {
        for (text in listOf("[\"$first\",\"$second\"]", "[ '$first' , \"$second\" ]", "\uFEFF ['$first','$second']\r\n")) {
            assertEquals(text, listOf(valid(first), valid(second)), readBridgeList(text))
        }
    }

    @Test
    fun `reads a list beside other lines`() {
        assertEquals(listOf(second, first, web), checkPastedText("$second\n['$first']\n$web").map { it.text })
    }

    @Test
    fun `every line of a list is checked on its own`() {
        val text = "['$first', 'obfs4 1.2.3.4 $FINGERPRINT', 'SocksPort 0.0.0.0:9050', '# note', ' ']"
        assertEquals(listOf(null, BridgeProblem.ADDRESS, BridgeProblem.UNKNOWN_TRANSPORT), problems(text))
        assertEquals("obfs4 1.2.3.4 $FINGERPRINT", checkPastedText(text)[1].text)
    }

    @Test
    fun `a list cannot carry a second option`() {
        assertEquals(emptyList<Any>(), readBridgeList("['$first\nSocksPort 0.0.0.0:9050']"))
        assertEquals(emptyList<Any>(), readBridgeList("['$first\\nSocksPort 0.0.0.0:9050']"))
        assertEquals(emptyList<Any>(), readBridgeList("['$first\", \"$second']"))
    }

    @Test
    fun `a damaged list gives nothing and stays in one piece`() {
        val damaged = listOf(
            "['$first', '$second'", "'$first', '$second']", "['$first', '$second]", "['$first, '$second']",
            "['$first' '$second']", "['$first',, '$second']", "['$first', '$second',]", "[, '$first']", "['$first\"]",
            "['$first'] '$second'", "[['$first']]", "[$first, $second]", "['$first', $second]", "['$first'; '$second']",
            "['$first, $second']",
        )
        for (text in damaged) {
            assertEquals(text, emptyList<Any>(), readBridgeList(text))
            assertEquals(text, 1, checkPastedText(text).size)
        }
    }

    @Test
    fun `other brackets are no list`() {
        for (text in listOf("", "[", "]", "[]", "[ ]", "['']", "[2001:db8::1]:443", "[2001:db8::1]", first)) {
            assertNull(text, bracketedLines(text))
        }
    }

    @Test
    fun `a damaged list names the character that is too much`() {
        assertEquals(listOf(BridgeProblem.FORBIDDEN_CHARACTER), problems("['$first', '$second"))
    }

    @Test
    fun `reads a very long list`() {
        val lines = List(5_000) { "'${obfs4("1.2.${it / 250}.${it % 250}:443")}'" }
        assertEquals(5_000, readBridgeList(lines.joinToString(", ", "[", "]")).size)
        assertEquals(1, checkPastedText(lines.joinToString(", ", "[")).size)
    }
}
