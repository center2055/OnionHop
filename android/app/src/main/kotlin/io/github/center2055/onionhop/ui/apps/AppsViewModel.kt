package io.github.center2055.onionhop.ui.apps

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

/** Keeps the list while the user looks at other screens. */
class AppsViewModel(private val installed: InstalledApps, val icons: AppIcons) : ViewModel() {
    private val _apps = MutableStateFlow<List<InstalledApp>?>(null)
    private var loading: Job? = null

    /** Null until the list has been read for the first time. */
    val apps: StateFlow<List<InstalledApp>?> = _apps.asStateFlow()

    /** Call it whenever the screen appears: apps may have come or gone. */
    fun refresh() {
        if (loading?.isActive == true) return
        loading = viewModelScope.launch { _apps.value = installed.load() }
    }
}
