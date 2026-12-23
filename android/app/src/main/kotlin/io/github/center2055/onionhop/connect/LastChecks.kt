package io.github.center2055.onionhop.connect

import io.github.center2055.onionhop.core.bridge.CheckMemory
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** Keeps a [CheckMemory] in a [file], which belongs in a folder that is never backed up. */
internal class LastChecks(private val file: TextFile, private val scope: CoroutineScope) {
    private val access = Mutex()
    private var isLoaded = false
    private val _memory = MutableStateFlow(CheckMemory())

    /** Empty until the file has been read, which takes a moment. */
    val memory: StateFlow<CheckMemory> = _memory.asStateFlow()

    init {
        change { it }
    }

    /** Returns at once. The changes happen in the order of the calls, also if the screen that made them is gone. */
    fun change(change: (CheckMemory) -> CheckMemory) {
        scope.launch(start = CoroutineStart.UNDISPATCHED) {
            access.withLock {
                if (!isLoaded) _memory.value = file.read()?.let(CheckMemory::fromJson) ?: CheckMemory()
                isLoaded = true
                val changed = change(_memory.value)
                if (changed == _memory.value) return@withLock
                _memory.value = changed
                file.write(changed.toJson())
            }
        }
    }
}
