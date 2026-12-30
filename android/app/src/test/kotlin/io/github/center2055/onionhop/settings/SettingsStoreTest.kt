package io.github.center2055.onionhop.settings

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.emptyPreferences
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.preferencesOf
import androidx.datastore.preferences.core.stringPreferencesKey
import io.github.center2055.onionhop.core.Transport
import io.github.center2055.onionhop.vpn.AppRule
import java.io.IOException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class SettingsStoreTest {
    @get:Rule
    val folder = TemporaryFolder()

    private val everythingChanged = Settings(
        country = "ir",
        transport = Transport.MEEK,
        useOwnBridges = true,
        ownBridges = "obfs4 192.0.2.10:443\nnot a bridge",
        chosenBridges = setOf("obfs4 192.0.2.10:443", "obfs4 192.0.2.11:443"),
        exitCountry = "se",
        mode = ConnectionMode.PROXY,
        apps = AppRule.Except(setOf("com.example.bank", "com.example.maps")),
        lastOnlyApps = setOf("com.example.chat"),
        lastExceptApps = setOf("com.example.game"),
        allowLan = true,
        allowLanProxy = true,
        proxySocksPort = 10000,
        proxyHttpPort = 10080,
        blockWhileConnecting = true,
        theme = ThemeSetting.DARK,
        dynamicColour = true,
        askForScreenLock = true,
        firstRunDone = true,
        tileOffered = true,
        hiddenVersion = 3_14_00_90,
    )

    private fun TestScope.store(storage: DataStore<Preferences>) = SettingsStore(storage, backgroundScope)

    @Test
    fun `everything comes back after a restart`() = runTest {
        val storage = FakeStorage()
        store(storage).update { everythingChanged }
        assertEquals(everythingChanged, store(storage).loaded.first())
    }

    @Test
    fun `a value that goes back to its default is gone after a restart`() = runTest {
        val storage = FakeStorage()
        val store = store(storage)
        store.update { everythingChanged }
        store.update { Settings() }
        assertEquals(Settings(), store(storage).loaded.first())
    }

    @Test
    fun `the first test build switch keeps its behaviour after migration`() {
        val off = preferencesOf(booleanPreferencesKey("use_vpn") to false)
        val on = preferencesOf(booleanPreferencesKey("use_vpn") to true)
        assertEquals(ConnectionMode.PROXY, off.toSettings().mode)
        assertEquals(ConnectionMode.VPN_AND_PROXY, on.toSettings().mode)
    }

    @Test
    fun `a saved mode wins over the old switch`() {
        val saved = preferencesOf(
            booleanPreferencesKey("use_vpn") to false,
            stringPreferencesKey("connection_mode") to ConnectionMode.VPN.name,
        )
        assertEquals(ConnectionMode.VPN, saved.toSettings().mode)
    }

    @Test
    fun `proxy ports come back, while an unusable pair becomes the defaults`() = runTest {
        val storage = FakeStorage()
        val chosen = Settings(proxySocksPort = 10000, proxyHttpPort = 10080)
        store(storage).update { chosen }
        assertEquals(chosen, store(storage).loaded.first())

        val equal = preferencesOf(
            intPreferencesKey("proxy_socks_port") to 10000,
            intPreferencesKey("proxy_http_port") to 10000,
        )
        assertEquals(Settings(), equal.toSettings())

        val tooLow = preferencesOf(
            intPreferencesKey("proxy_socks_port") to 80,
            intPreferencesKey("proxy_http_port") to 10080,
        )
        assertEquals(Settings(), tooLow.toSettings())
    }

    @Test
    fun `the one bridge that an older version has saved stays picked`() {
        val saved = preferencesOf(stringPreferencesKey("chosen_bridge") to "obfs4 192.0.2.10:443")
        assertEquals(setOf("obfs4 192.0.2.10:443"), saved.toSettings().chosenBridges)

        val rewritten = saved.toMutablePreferences().apply { write(toSettings().copy(chosenBridges = emptySet())) }
        assertEquals(emptySet<String>(), rewritten.toSettings().chosenBridges)
    }

    @Test
    fun `nobody sees settings before they are loaded`() = runTest {
        val disk = CompletableDeferred<Unit>()
        val store = store(FakeStorage(beforeReading = disk::await))
        runCurrent()
        assertNull(store.settings.value)

        val change = launch { store.update { it.copy(allowLan = true) } }
        runCurrent()
        assertNull(store.settings.value)

        disk.complete(Unit)
        change.join()
        assertEquals(Settings(allowLan = true), store.settings.value)
    }

    @Test
    fun `a change counts before it is saved`() = runTest {
        val disk = CompletableDeferred<Unit>()
        val store = store(FakeStorage(beforeWriting = disk::await))
        store.loaded.first()
        val change = launch(start = CoroutineStart.UNDISPATCHED) { store.update { it.copy(country = "ru") } }
        assertEquals("ru", store.settings.value?.country)
        assertTrue(change.isActive)
        disk.complete(Unit)
    }

    @Test
    fun `vanilla bridges are stored like the others`() = runTest {
        val chosen = Settings(transport = Transport.VANILLA, useOwnBridges = true, ownBridges = "192.0.2.7:9001 ${"A".repeat(40)}")
        val storage = FakeStorage()
        store(storage).update { chosen }
        assertEquals(chosen, store(storage).loaded.first())
        assertEquals(listOf(Transport.VANILLA), chosen.connectChoices().ownBridges.map { it.transport })
    }

    /** So a way into Tor that a newer version has saved only becomes Automatic again. */
    @Test
    fun `values that make no sense become defaults and the rest stays`() = runTest {
        val storage = FakeStorage(
            preferencesOf(
                stringPreferencesKey("country") to "Iran",
                stringPreferencesKey("exit_country") to "s\n",
                stringPreferencesKey("transport") to "conjure",
                stringPreferencesKey("theme") to "SEPIA",
                stringPreferencesKey("app_rule") to "some",
                intPreferencesKey("allow_lan") to 1,
                stringPreferencesKey("own_bridges") to "kept",
            ),
        )
        assertEquals(Settings(ownBridges = "kept"), store(storage).loaded.first())
    }

    @Test
    fun `a disk that cannot be read gives defaults`() = runTest {
        val storage = FakeStorage(beforeReading = { throw IOException() })
        assertEquals(Settings(), store(storage).loaded.first())
    }

    @Test
    fun `a damaged file gives defaults`() = runTest {
        val file = folder.newFile("settings.preferences_pb").apply { writeBytes(ByteArray(64) { -1 }) }
        assertEquals(Settings(), store(settingsStorage(file)).loaded.first())
    }

    /** DataStore without a file, because replacing a file needs a POSIX file system. */
    private class FakeStorage(
        stored: Preferences = emptyPreferences(),
        private val beforeReading: suspend () -> Unit = {},
        private val beforeWriting: suspend () -> Unit = {},
    ) : DataStore<Preferences> {
        private val stored = MutableStateFlow(stored)

        override val data: Flow<Preferences> = flow {
            beforeReading()
            emit(this@FakeStorage.stored.value)
        }

        override suspend fun updateData(transform: suspend (t: Preferences) -> Preferences): Preferences {
            beforeWriting()
            return transform(stored.value).also { stored.value = it }
        }
    }
}
