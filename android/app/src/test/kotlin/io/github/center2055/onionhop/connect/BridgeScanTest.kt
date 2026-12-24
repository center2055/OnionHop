package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.BridgeLine
import io.github.center2055.onionhop.core.bridge.FrontCheck
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class BridgeScanTest {
    /** Every contact takes a second. Remembers how many there were at once. */
    private class SlowServers(private val servers: ServerCheck) : ServerCheck by servers {
        var open = 0
        var most = 0
        var ended = 0

        override suspend fun connects(host: String, port: Int): Long? {
            most = maxOf(most, ++open)
            try {
                delay(1_000)
                return servers.connects(host, port)
            } finally {
                open--
                ended++
            }
        }
    }

    @Test
    fun `asks every bridge once and in order`() = runBlocking {
        val servers = FakeServers(alive = setOf(obfs4(2), webtunnel(4), vanilla(5)))
        val bridges = listOf(obfs4(1), obfs4(2), webtunnel(3), webtunnel(4), vanilla(5), vanilla(6))
        val results = BridgeScan(servers).check(bridges).toList()
        val expected = listOf(
            CheckedBridge(obfs4(1), answered = false), CheckedBridge(obfs4(2), answered = true, millis = 100),
            CheckedBridge(webtunnel(3), answered = false), CheckedBridge(webtunnel(4), answered = true, millis = 100),
            CheckedBridge(vanilla(5), answered = true, millis = 100), CheckedBridge(vanilla(6), answered = false),
        )
        assertEquals(expected, results)
        assertEquals(bridges.map { it.host }, servers.asked)
        assertEquals(emptyList<CheckedBridge>(), BridgeScan(servers).check(emptyList()).toList())
    }

    @Test
    fun `asks a few at a time`() = runTest {
        val servers = SlowServers(FakeServers())
        val results = BridgeScan(servers).check((1..20).map(::obfs4)).toList()
        assertEquals(20, results.size)
        assertEquals(8, servers.most)
        assertEquals(3_000, currentTime)
    }

    @Test
    fun `contacts nobody any more once enough have answered`() = runTest {
        val all = (1..100).map(::obfs4)
        val asked = FakeServers(alive = all.toSet())
        val results = BridgeScan(SlowServers(asked)).check(all, enough = 10).toList()
        assertEquals(10, results.size)
        assertEquals(10, asked.asked.size)
    }

    @Test
    fun `goes on until enough have answered`() = runTest {
        val all = (1..100).map(::obfs4)
        val alive = all.filterIndexed { index, _ -> index % 3 == 2 }
        val servers = FakeServers(alive = alive.toSet())
        val results = BridgeScan(SlowServers(servers)).check(all, enough = 10).toList()
        assertEquals(10, results.count { it.answered })
        assertEquals(alive.take(10), results.filter { it.answered }.map { it.bridge })
        assertEquals("not one more than needed", 30, servers.asked.size)
    }

    @Test
    fun `whoever stops ends the contacts too`() = runTest {
        val asked = FakeServers()
        val servers = SlowServers(asked)
        val scan = launch { BridgeScan(servers).check((1..100).map(::obfs4)).toList() }
        advanceTimeBy(1_500)
        assertEquals(8, servers.open)
        scan.cancelAndJoin()
        assertEquals(0, servers.open)
        assertEquals(16, servers.ended)
        advanceTimeBy(60_000)
        assertEquals(8, asked.asked.size)
    }

    @Test
    fun `one living front is enough, and nobody is asked after it`() = runBlocking {
        val servers = FakeServers(aliveFronts = setOf("b.example"))
        val bridges = listOf(snowflake("a.example", "b.example", "c.example"), snowflake("d.example"))
        val results = BridgeScan(servers).check(bridges).toList()
        assertEquals(setOf(CheckedBridge(bridges[0], answered = true), CheckedBridge(bridges[1], answered = false)), results.toSet())
        assertEquals(setOf("a.example", "b.example", "d.example"), servers.asked.toSet())
    }

    /** The front of an AMP cache cannot be asked to pass something on, so a handshake has to do. */
    @Test
    fun `asks the host itself if there is no front to test`() = runBlocking {
        val hosts = mutableListOf<String>()
        val servers = object : ServerCheck by FakeServers() {
            override suspend fun forwards(check: FrontCheck, onWrongDate: () -> Unit) = error("not needed")
            override suspend fun hasTls(host: String): Boolean = hosts.add(host)
        }
        val bridge = overAmpCache()
        assertEquals(listOf(CheckedBridge(bridge, answered = true)), BridgeScan(servers).check(listOf(bridge)).toList())
        assertEquals(listOf("front.example"), hosts)
    }

    @Test
    fun `one bridge without an answer does not hold up the others`() = runTest {
        val servers = object : ServerCheck by FakeServers(alive = setOf(obfs4(2))) {
            override suspend fun acceptsWebtunnel(line: BridgeLine): Long? = awaitCancellation()
        }
        val results = mutableListOf<CheckedBridge>()
        val scan = launch { BridgeScan(servers).check(listOf(webtunnel(1), obfs4(2))).collect(results::add) }
        advanceTimeBy(1)
        assertTrue(results.single().answered)
        scan.cancelAndJoin()
    }
}
