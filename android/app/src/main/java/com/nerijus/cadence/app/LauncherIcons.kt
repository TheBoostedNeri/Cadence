package com.nerijus.cadence.app

import android.content.ComponentName
import android.content.Context
import android.content.pm.PackageManager
import com.nerijus.cadence.designsystem.AppAccent

/** Shows the launcher icon in [accent]'s colour: each accent has its own launcher alias in the
 *  manifest, and only the chosen one is enabled. */
fun showLauncherIcon(context: Context, accent: AppAccent) {
    val appContext = context.applicationContext
    val packageManager = appContext.packageManager
    AppAccent.entries.forEach { each ->
        packageManager.setComponentEnabledSetting(
            ComponentName(appContext, "${appContext.packageName}.Launcher${each.name}"),
            if (each == accent) PackageManager.COMPONENT_ENABLED_STATE_ENABLED else PackageManager.COMPONENT_ENABLED_STATE_DISABLED,
            PackageManager.DONT_KILL_APP,
        )
    }
}
