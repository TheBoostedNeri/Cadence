import org.jetbrains.compose.desktop.application.dsl.TargetFormat

plugins {
    kotlin("jvm") version "2.4.21"
    id("org.jetbrains.kotlin.plugin.compose") version "2.4.21"
    id("org.jetbrains.compose") version "1.13.0"
}

/**
 * The JetBrains Runtime with JCEF (Chromium) built in, which plays YouTube's IFrame player
 * offscreen. Gradle must run on it, so the compiler sees the `jcef` module, and the app ships it.
 * See README.md for where to get it.
 */
val jbrHome: String = System.getProperty("java.home")
val hasJcef = File(jbrHome, "release").takeIf { it.isFile }?.readText()?.contains("jcef") == true
if (!hasJcef) {
    logger.warn(
        "Cadence for Windows needs the JetBrains Runtime with JCEF. Gradle is running on $jbrHome, " +
            "which has no jcef module. Set JAVA_HOME to a jbrsdk_jcef runtime (see README.md)."
    )
}

dependencies {
    implementation("org.jetbrains.compose.ui:ui:1.13.0")
    implementation("org.jetbrains.compose.foundation:foundation:1.13.0")
}

kotlin {
    compilerOptions {
        // JCEF is a JDK module in the JetBrains Runtime, not a library on the classpath.
        freeCompilerArgs.add("-Xadd-modules=jcef")
    }
}

compose.desktop {
    application {
        mainClass = "com.nerijus.cadence.desktop.MainKt"
        javaHome = jbrHome
        jvmArgs += listOf("--add-modules=jcef")

        nativeDistributions {
            packageName = "Cadence"
            packageVersion = "0.5.0"
            description = "Cadence for Windows"
            vendor = "Cadence"
            // JCEF's natives (libcef, jcef_helper) come with its module; ship the whole runtime
            // until the exact set of modules is known.
            includeAllModules = true
            targetFormats(TargetFormat.Msi, TargetFormat.Dmg)
            windows {
                menuGroup = "Cadence"
                upgradeUuid = "6b6f7a59-3f2e-4b8a-9a4f-2f4f8c1d5e21"
            }
        }
    }
}

/**
 * Compose trims the runtime with `jlink --strip-native-commands`, which drops JCEF's helper
 * program from `bin`. Chromium runs its renderer, GPU and audio processes from it, and JCEF
 * looks for it beside `java`, so it goes back in.
 */
tasks.matching { it.name == "createRuntimeImage" }.configureEach {
    doLast {
        val helper = File(jbrHome, "bin/jcef_helper.exe")
        if (helper.isFile) {
            helper.copyTo(layout.buildDirectory.file("compose/tmp/main/runtime/bin/jcef_helper.exe").get().asFile, overwrite = true)
        }
    }
}
