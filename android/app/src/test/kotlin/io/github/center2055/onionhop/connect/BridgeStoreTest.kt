package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.core.Transport.OBFS4
import java.io.File
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class BridgeStoreTest {
    @get:Rule val folder = TemporaryFolder()

    private val builtIn = snowflake("front.example")
    private val bundled = mapOf(
        "map.json" to mapJson("ir", obfs4(1)),
        "builtin.txt" to builtIn.raw,
        "obfs4.txt" to obfs4(2).raw,
        "webtunnel.txt" to webtunnel(3).raw,
        "vanilla.txt" to vanilla(4).raw,
    )

    private fun store(installedAtMillis: Long = 1) = BridgeStore(folder.root, installedAtMillis, bundled::getValue)

    @Test
    fun `starts with what came with the app`() = runBlocking {
        val known = store().load("IR")
        assertEquals(listOf(OBFS4), known.advice?.transports)
        assertEquals(listOf(obfs4(1)), known.country)
        assertEquals(listOf(builtIn, obfs4(2), webtunnel(3), vanilla(4)), known.others)
        assertNull(store().renewedAtMillis)
    }

    @Test
    fun `prefers what was saved, also after a restart`() = runBlocking {
        store().saveMap(mapJson("ru", webtunnel(5)))
        store().saveList(OBFS4, listOf(obfs4(6), obfs4(7)))
        store().saveFromTor("RU", listOf(obfs4(8)))

        val known = store().load("RU")
        assertEquals(listOf(Transport.WEBTUNNEL), known.advice?.transports)
        assertEquals(listOf(obfs4(8), webtunnel(5)), known.country)
        assertEquals(listOf(builtIn, obfs4(6), obfs4(7), webtunnel(3), vanilla(4)), known.others)
        assertTrue(store().renewedAtMillis != null)
        assertNull(store().load("IR").advice)
    }

    @Test
    fun `uses bridges of Tor only in the country they are for, and no copies of built-in ones`() = runBlocking {
        store().saveFromTor(null, listOf(builtIn, obfs4(8)))
        assertEquals(listOf(obfs4(8)), store().load(null).country)
        assertEquals(emptyList<Any>(), store().load("RU").country)
    }

    @Test
    fun `goes back to the files of a newer app`() = runBlocking {
        store().saveMap(mapJson("ru", webtunnel(5)))
        store().saveList(OBFS4, listOf(obfs4(6)))
        store().saveFromTor("IR", listOf(obfs4(8)))
        val updated = store(installedAtMillis = System.currentTimeMillis() + 60_000)
        assertNull(updated.renewedAtMillis)
        val known = updated.load("IR")
        assertEquals(listOf(obfs4(1)), known.country)
        assertEquals(listOf(builtIn, obfs4(2), webtunnel(3), vanilla(4)), known.others)
    }

    @Test
    fun `ignores damaged and huge files and bad lines`() = runBlocking {
        File(folder.root, "map.json").writeText("""{"ir":{"settings":[{"bri""")
        File(folder.root, "webtunnel.txt").writeText("SocksPort 0.0.0.0:9050\n${webtunnel(9).raw}\nwebtunnel broken")
        File(folder.root, "obfs4.txt").writeText("${obfs4(9).raw}\n" + "#".repeat(600 * 1024))
        val known = store().load("IR")
        assertEquals(listOf(obfs4(1)), known.country)
        assertEquals(listOf(builtIn, obfs4(2), webtunnel(9), vanilla(4)), known.others)
    }

    @Test
    fun `leaves no half file behind`() = runBlocking {
        store().saveList(OBFS4, listOf(obfs4(6)))
        store().saveList(OBFS4, listOf(obfs4(7)))
        assertEquals(listOf("obfs4.txt"), folder.root.list()?.toList())
        assertEquals(listOf(builtIn, obfs4(7), webtunnel(3), vanilla(4)), store().load(null).others)
    }

    @Test
    fun `keeps a renewed list of vanilla bridges like the others`() = runBlocking {
        store().saveList(Transport.VANILLA, listOf(vanilla(6), vanilla(7)))
        assertEquals(listOf(builtIn, obfs4(2), webtunnel(3), vanilla(6), vanilla(7)), store().load(null).others)
    }

    @Test
    fun `survives a folder that cannot be written`() = runBlocking {
        val blocked = BridgeStore(folder.newFile("taken"), 1, bundled::getValue)
        blocked.saveMap(mapJson("ru", webtunnel(5)))
        assertEquals(listOf(obfs4(1)), blocked.load("IR").country)
    }
}
