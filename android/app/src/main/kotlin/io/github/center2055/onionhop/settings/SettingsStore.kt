package io.github.center2055.onionhop.settings

import androidx.datastore.core.DataStore
import androidx.datastore.core.handlers.ReplaceFileCorruptionHandler
import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.emptyPreferences
import java.io.File
import java.io.IOException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/** Keeps the [Settings] in memory and on disk. There may be only one for a file. */
class SettingsStore(private val storage: DataStore<Preferences>, scope: CoroutineScope) {
    private val current = MutableStateFlow<Settings?>(null)

    /** Null until they are loaded, which takes a moment after the start of the app. */
    val settings: StateFlow<Settings?> = current.asStateFlow()

    /** The same, but waits until they are loaded. */
    val loaded: Flow<Settings> = current.filterNotNull()

    init {
        scope.launch { current.value = read() }
    }

    /**
     * The change counts at once and is on disk when this returns.
     *
     * @throws IOException if it could not be saved. It then lasts until the app ends.
     */
    suspend fun update(change: (Settings) -> Settings) {
        loaded.first()
        current.update { it?.let(change) }
        // Takes the newest settings, not those of this call: two calls may arrive here in either order.
        storage.edit { it.write(loaded.first()) }
    }

    private suspend fun read(): Settings = try {
        storage.data.first().toSettings()
    } catch (_: IOException) {
        Settings()
    }
}

/** A file that cannot be read is replaced by an empty one. */
fun settingsStorage(file: File): DataStore<Preferences> = PreferenceDataStoreFactory.create(
    corruptionHandler = ReplaceFileCorruptionHandler { emptyPreferences() },
    produceFile = { file },
)
