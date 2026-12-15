pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
        // NewPipeExtractor, for experimental downloads, is published only on JitPack.
        maven("https://jitpack.io") {
            content { includeGroupByRegex("com\\.github\\.(?i)teamnewpipe") }
        }
    }
}

rootProject.name = "Cadence"

// The Android app, the code it shares with the desktop app, and the desktop app for Windows.
include(":app", ":shared", ":desktop")
