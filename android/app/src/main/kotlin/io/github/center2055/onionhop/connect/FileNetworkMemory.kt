package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.smart.NetworkMemory
import io.github.center2055.onionhop.core.smart.NetworkMemoryStore
import java.io.File
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** Keeps what Smart Connect learned in a file, which belongs in a folder that is never backed up. */
internal class FileNetworkMemory(file: File) : NetworkMemoryStore {
    private val file = TextFile(file)
    private val access = Mutex()

    override suspend fun read(): NetworkMemory = access.withLock { load() }

    override suspend fun update(change: (NetworkMemory) -> NetworkMemory) =
        access.withLock { file.write(change(load()).toJson()) }

    private suspend fun load(): NetworkMemory = file.read()?.let(NetworkMemory::fromJson) ?: NetworkMemory()
}
