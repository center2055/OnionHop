package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport.OBFS4
import io.github.center2055.onionhop.core.Transport.SNOWFLAKE
import io.github.center2055.onionhop.core.Transport.WEBTUNNEL
import io.github.center2055.onionhop.core.bridge.BridgeSelector
import io.github.center2055.onionhop.core.bridge.BridgeSources
import java.security.cert.CertificateExpiredException
import java.security.cert.CertificateException
import javax.net.ssl.SSLHandshakeException
import kotlin.random.Random
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class BridgeProbeTest {
    private fun probe(sources: BridgeSources, servers: FakeServers) =
        BridgeProbe(sources, BridgeSelector(Random(1)), servers)

    @Test
    fun `leaves out silent bridges as soon as one answers`() = runBlocking {
        val sources = BridgeSources(country = listOf(obfs4(1), obfs4(2)), snapshot = listOf(obfs4(3), obfs4(4)))
        val probe = probe(sources, FakeServers(alive = setOf(obfs4(2), obfs4(4))))
        assertEquals(2, probe.countReachable(OBFS4))
        assertEquals(setOf(obfs4(2), obfs4(4)), probe.linesFor(OBFS4).toSet())
    }

    @Test
    fun `keeps all bridges if none answers`() = runBlocking {
        val probe = probe(BridgeSources(country = listOf(webtunnel(1), webtunnel(2))), FakeServers())
        assertEquals(0, probe.countReachable(WEBTUNNEL))
        assertEquals(2, probe.linesFor(WEBTUNNEL).size)
    }

    @Test
    fun `contacts only a few servers`() = runBlocking {
        val servers = FakeServers()
        val probe = probe(BridgeSources(snapshot = (1..60).map(::obfs4)), servers)
        probe.countReachable(OBFS4)
        assertEquals(8, servers.asked.size)
        assertTrue(probe.linesFor(OBFS4).size <= 6)
    }

    @Test
    fun `goes through all own bridges before it starts over`() {
        val own = (1..14).map(::obfs4) + webtunnel(1)
        val probe = probe(BridgeSources(own, snapshot = listOf(obfs4(50))), FakeServers())
        val attempts = List(3) { probe.linesFor(OBFS4) }
        assertEquals(listOf(6, 6, 2), attempts.map { it.size })
        assertEquals((1..14).map(::obfs4).toSet(), attempts.flatten().toSet())
        assertEquals(6, probe.linesFor(OBFS4).size)
        assertEquals(listOf(webtunnel(1)), probe.linesFor(WEBTUNNEL))
    }

    @Test
    fun `tests lines first only if there are more than one attempt can use`() = runBlocking {
        val servers = FakeServers(alive = setOf(obfs4(7)))
        probe(BridgeSources(own = (1..6).map(::obfs4)), servers).checkLines(OBFS4)
        assertEquals(0, servers.asked.size)
        val many = probe(BridgeSources(own = (1..7).map(::obfs4)), servers)
        many.checkLines(OBFS4)
        assertEquals(7, servers.asked.size)
        assertEquals(obfs4(7), many.linesFor(OBFS4).first())
    }

    @Test
    fun `knows which lines are new`() = runBlocking {
        val probe = probe(
            BridgeSources(country = listOf(snowflake("dead.example", "a.example"), obfs4(1))),
            FakeServers(aliveFronts = setOf("a.example")),
        )
        probe.checkFronts(SNOWFLAKE)
        probe.linesFor(SNOWFLAKE)
        probe.linesFor(OBFS4)
        val given = listOf(snowflake("a.example", "dead.example"), snowflake("new.example"), obfs4(1), obfs4(2))
        assertEquals(listOf(snowflake("new.example"), obfs4(2)), probe.unused(given))
    }

    @Test
    fun `one expired front says nothing about the clock`() = runBlocking {
        for ((fronts, expected) in listOf(arrayOf("a.example") to false, arrayOf("a.example", "b.example") to true)) {
            val servers = FakeServers().apply { frontsHaveWrongDate = true }
            val probe = probe(BridgeSources(country = listOf(snowflake(*fronts))), servers)
            probe.checkFronts(SNOWFLAKE)
            assertEquals(expected, probe.clockLooksWrong)
        }
    }

    @Test
    fun `finds the date problem inside an exception`() {
        val expired = CertificateException("chain", CertificateExpiredException())
        assertTrue(SSLHandshakeException("failed").initCause(expired).isAboutDate())
        assertFalse(SSLHandshakeException("failed").isAboutDate())
    }
}
