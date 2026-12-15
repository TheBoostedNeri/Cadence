import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    alias(libs.plugins.kotlin.multiplatform)
    alias(libs.plugins.android.kotlin.multiplatform.library)
    alias(libs.plugins.kotlin.compose)
}

/**
 * Code the Android app shares with the desktop app: models, the YouTube, Apple Music and lyrics
 * clients, and the design system. Both targets run on the JVM, so common code can use the JDK.
 */
kotlin {
    android {
        namespace = "com.nerijus.cadence.shared"
        // 37.1, which Compose 1.13 needs.
        compileSdk {
            version = release(37) { minorApiLevel = 1 }
        }
        minSdk = 29
        compilerOptions { jvmTarget.set(JvmTarget.JVM_17) }
        // Common tests run on the build machine's JVM for Android too.
        withHostTest {}
    }

    jvm("desktop") {
        compilerOptions { jvmTarget.set(JvmTarget.JVM_17) }
    }

    sourceSets {
        commonMain.dependencies {
            api(libs.compose.runtime)
            api(libs.compose.foundation)
            api(libs.compose.ui)
            api(libs.compose.material3)
            implementation(libs.compose.material3.navigation.suite)
            api(libs.compose.material.icons.extended)
            api(libs.kotlinx.coroutines.core)
            implementation(libs.newpipe.extractor)
            // Compile-time only on Android, which has its own org.json (see below).
            implementation(libs.org.json)
        }
        androidMain.dependencies {
            implementation(libs.androidx.activity.compose)
            implementation(libs.androidx.core.ktx)
        }
        commonTest.dependencies {
            implementation(kotlin("test"))
        }
    }
}

// Android's org.json is built in and differs from the Maven one, so Android code is compiled
// against Android's and the Maven copy stays out of the app.
configurations.matching { it.name.startsWith("android") && it.isCanBeResolved }.configureEach {
    exclude(group = "org.json", module = "json")
}
