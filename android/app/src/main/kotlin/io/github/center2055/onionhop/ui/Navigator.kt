package io.github.center2055.onionhop.ui

import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.Saver
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.SnapshotStateList

/** Every place in the app. */
enum class Destination {
    HOME, APPS, SETTINGS,
    BRIDGE, OWN_BRIDGES, SCAN, COUNTRY, EXIT, ALWAYS_ON, HIDE, LOGS, ABOUT, LICENCES;

    companion object {
        /** In the navigation bar. Everything else opens on top of one of these. */
        val Top = listOf(HOME, APPS, SETTINGS)
    }
}

/** Remembers where the user is: one stack of screens for each destination in the navigation bar. */
@Stable
class Navigator private constructor(top: Destination, private val stacks: Map<Destination, SnapshotStateList<Destination>>) {
    constructor() : this(Destination.HOME, Destination.Top.associateWith { mutableStateListOf(it) })

    /** The selected destination of the navigation bar. */
    var top by mutableStateOf(top)
        private set

    /** The screens over [top], which itself is the first. */
    fun stackOf(top: Destination): List<Destination> = stacks.getValue(top)

    /** Opens a screen, or goes back to it if it is already open below the current one. */
    fun open(destination: Destination) {
        if (destination in Destination.Top && destination != top) {
            top = destination
            return
        }
        val stack = stacks.getValue(top)
        val position = stack.indexOf(destination)
        if (position < 0) stack += destination else stack.removeRange(position + 1, stack.size)
    }

    /** From the first screen of Apps and Settings back leads to Home. On Home Android closes the app instead. */
    fun back() {
        val stack = stacks.getValue(top)
        if (stack.size > 1) stack.removeAt(stack.lastIndex) else top = Destination.HOME
    }

    companion object {
        /** The names of [top] and of the screens in each stack. */
        val Saver = Saver<Navigator, ArrayList<ArrayList<String>>>(
            save = { navigator ->
                val stacks = listOf(listOf(navigator.top)) + navigator.stacks.values
                ArrayList(stacks.map { stack -> ArrayList(stack.map { it.name }) })
            },
            restore = { saved -> restore(saved) },
        )

        /** Null, so a fresh start, if the state comes from another version of the app. */
        private fun restore(saved: List<List<String>>): Navigator? {
            val known = Destination.entries.associateBy { it.name }
            val stacks = saved.map { names -> names.map { known[it] ?: return null } }
            val top = stacks.first().single()
            return Navigator(top, stacks.drop(1).associate { it.first() to mutableStateListOf(*it.toTypedArray()) })
        }
    }
}
