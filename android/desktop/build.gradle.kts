import org.jetbrains.compose.desktop.application.dsl.TargetFormat
import java.util.Properties

plugins {
    alias(libs.plugins.kotlin.jvm)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.compose.multiplatform)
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

/**
 * The iPhone app's build settings, as the Android app reads them: `KEY = value` lines from
 * Config/Base.xcconfig, overridden by the git-ignored Config/Secrets.xcconfig.
 */
val xcconfigFiles = listOf("Base.xcconfig", "Secrets.xcconfig").map { rootDir.resolve("../Config/$it") }
val appVersion = "0.5.0"

/** Writes the values the app reads at launch to `cadence-config.properties`, a resource. */
val writeAppConfig = tasks.register("writeAppConfig") {
    val output = layout.buildDirectory.dir("generated/appConfig")
    inputs.files(xcconfigFiles.filter { it.isFile })
    inputs.property("version", appVersion)
    outputs.dir(output)
    doLast {
        val values = xcconfigFiles
            .filter { it.isFile }
            .flatMap { it.readLines() }
            .map { it.substringBefore("//").trim() }
            .filter { "=" in it && !it.startsWith("#") }
            .associate { it.substringBefore("=").trim() to it.substringAfter("=").trim() }
        val properties = Properties()
        // DESKTOP_GOOGLE_CLIENT_ID and its secret: a "Desktop app" OAuth client, for loopback sign-in.
        listOf(
            "YOUTUBE_API_KEY",
            "CADENCE_BUNDLE_IDENTIFIER",
            "GOOGLE_CLIENT_ID",
            "DESKTOP_GOOGLE_CLIENT_ID",
            "DESKTOP_GOOGLE_CLIENT_SECRET",
        ).forEach { key ->
            properties.setProperty(key, values[key].orEmpty())
        }
        properties.setProperty("VERSION", appVersion)
        val file = output.get().file("cadence-config.properties").asFile
        file.parentFile.mkdirs()
        file.outputStream().use { properties.store(it, null) }
    }
}

sourceSets.main {
    resources.srcDir(writeAppConfig)
}

dependencies {
    implementation(project(":shared"))
    implementation(libs.compose.ui)
    implementation(libs.compose.foundation)
    // The audio page's messages. Android has its own org.json; desktop uses Maven's, as :shared does.
    implementation(libs.org.json)
    // Dispatchers.Main on the AWT event thread.
    implementation(libs.kotlinx.coroutines.swing)

    testImplementation(kotlin("test"))
}

tasks.test {
    jvmArgs("--add-modules=jcef", "--enable-native-access=ALL-UNNAMED")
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
        // The token store calls Windows' Data Protection API through the foreign function API.
        jvmArgs += listOf("--add-modules=jcef", "--enable-native-access=ALL-UNNAMED")

        nativeDistributions {
            packageName = "Cadence"
            packageVersion = appVersion
            description = "Cadence for Windows"
            vendor = "Cadence"
            // What :desktop:suggestRuntimeModules finds the code uses, with JCEF (whose module
            // brings Chromium's natives), plus the screen reader bridge and Windows' certificate
            // store, which are loaded by name rather than linked.
            modules(
                "java.instrument",
                "java.net.http",
                "jcef",
                "jdk.dynalink",
                "jdk.httpserver",
                "jdk.unsupported",
                "jdk.accessibility",
                "jdk.crypto.mscapi",
            )
            targetFormats(TargetFormat.Msi, TargetFormat.Dmg)
            windows {
                // Rendered from src/main/resources/icon/Cadence.svg, the iPhone app's icon flattened.
                iconFile.set(project.file("icons/Cadence.ico"))
                // Installs for the user who runs it, in %LOCALAPPDATA%, with no administrator
                // prompt, so the app can later update itself.
                perUserInstall = true
                menu = true
                menuGroup = "Cadence"
                shortcut = true
                upgradeUuid = "6b6f7a59-3f2e-4b8a-9a4f-2f4f8c1d5e21"
            }
        }
    }
}

/**
 * Compose builds the runtime with jlink, which leaves out the Chromium files the JetBrains Runtime
 * keeps in `bin` beside `java`: the helper program Chromium runs its renderer, GPU and audio
 * processes from (`--strip-native-commands` drops it), and Chromium's own data, which no module
 * lists. Without them Chromium can't start and the app quits as it opens, so they go back in.
 */
val chromiumFiles = listOf(
    "jcef_helper.exe",
    "icudtl.dat",
    "v8_context_snapshot.bin",
    "resources.pak",
    "chrome_100_percent.pak",
    "chrome_200_percent.pak",
    "locales",
)

tasks.matching { it.name == "createRuntimeImage" }.configureEach {
    doLast {
        val runtimeBin = layout.buildDirectory.dir("compose/tmp/main/runtime/bin").get().asFile
        chromiumFiles.map { File(jbrHome, "bin/$it") }.filter { it.exists() }.forEach { source ->
            source.copyRecursively(File(runtimeBin, source.name), overwrite = true)
        }
    }
}
