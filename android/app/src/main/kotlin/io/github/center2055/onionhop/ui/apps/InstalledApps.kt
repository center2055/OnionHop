package io.github.center2055.onionhop.ui.apps

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.ApplicationInfo
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Reads from Android which apps there are. */
class InstalledApps(context: Context) {
    private val packageManager = context.packageManager
    private val ownPackage = context.packageName

    /** Sorted by name. Reading hundreds of names takes a moment. */
    suspend fun load(): List<InstalledApp> = withContext(Dispatchers.IO) {
        val launcher = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
        val openable = packageManager.queryIntentActivities(launcher, 0).map { it.activityInfo.packageName }.toSet()
        packageManager.getInstalledPackages(PackageManager.GET_PERMISSIONS)
            .filter { it.packageName != ownPackage && it.usesInternet }
            .mapNotNull { app -> app.applicationInfo?.let { describe(it, app.packageName in openable) } }
            .sortedByName()
    }

    private val PackageInfo.usesInternet: Boolean
        get() = requestedPermissions.orEmpty().contains(Manifest.permission.INTERNET)

    private fun describe(app: ApplicationInfo, canBeOpened: Boolean) = InstalledApp(
        name = app.loadLabel(packageManager).toString().trim(),
        packageName = app.packageName,
        // Browsers and shops often come with the phone, but nobody would look for them among the system apps.
        isSystem = app.flags and ApplicationInfo.FLAG_SYSTEM != 0 && !canBeOpened,
    )
}
