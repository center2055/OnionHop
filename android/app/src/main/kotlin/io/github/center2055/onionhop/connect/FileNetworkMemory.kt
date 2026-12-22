package io.github.center2055.onionhop.connect

import android.util.AtomicFile
import io.github.center2055.onionhop.core.smart.NetworkMemory
import io.github.center2055.onionhop.core.smart.NetworkMemoryStore
import java.io.File
import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

/** Keeps what Smart Connect learned in [file], which belongs in a folder that is never backed up. */
internal class FileNetworkMemory(file: File) : NetworkMemoryStore {
    private val file = AtomicFile(file)
    private val access = Mutex()

    override suspend fun read(): NetworkMemory = access.withLock { load() }

    override suspend fun update(change: (NetworkMemory) -> NetworkMemory) = access.withLock { save(change(load())) }

    private suspend fun load(): NetworkMemory = withContext(Dispatchers.IO) {
        try {
            NetworkMemory.fromJson(file.readFully().decodeToString())
        } catch (_: IOException) {
            NetworkMemory()
        }
    }

    private suspend fun save(memory: NetworkMemory) = withContext(Dispatchers.IO) {
        try {
            val output = file.startWrite()
            try {
                output.write(memory.toJson().encodeToByteArray())
                file.finishWrite(output)
            } catch (e: IOException) {
                file.failWrite(output)
                throw e
            }
        } catch (_: IOException) {
            // A full disk must not stop anybody from connecting.
        }
    }
}
