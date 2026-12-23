package io.github.center2055.onionhop.core.map

import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.bridge.obfs4
import org.junit.Assert.assertEquals
import org.junit.Test

class MoatTest {
    @Test
    fun `writes the request`() {
        assertEquals("""{"country":"ir","transports":["webtunnel","snowflake","obfs4"]}""", Moat.requestBody("IR"))
        assertEquals("""{"transports":["webtunnel","snowflake","obfs4"]}""", Moat.requestBody(country = null))
    }

    @Test
    fun `reads bridges in the order of the server`() {
        val answer = Moat.parseAnswer(
            """{"settings":[{"bridges":{"type":"snowflake","source":"builtin"}},{"bridges":{"type":"obfs4",
                "source":"bridgedb","bridge_strings":["${obfs4("1.2.3.4:443")}"]}}],"country":"ir"}""",
        ) as MoatAnswer.Bridges
        assertEquals(listOf(SNOWFLAKE, OBFS4), answer.bridges.transports)
        assertEquals(listOf(obfs4("1.2.3.4:443")), answer.bridges.lines.map { it.raw })
    }

    @Test
    fun `tells no advice from an error`() {
        assertEquals(MoatAnswer.NoSpecialSettings, Moat.parseAnswer("""{"settings":[],"country":"de"}"""))
        assertEquals(MoatAnswer.Failed(406), Moat.parseAnswer("""{"errors":[{"code":406,"detail":"no country"}]}"""))
        for (json in listOf("", "{}", "<html>blocked</html>")) assertEquals(MoatAnswer.Failed(null), Moat.parseAnswer(json))
    }
}
