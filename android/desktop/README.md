# Cadence for Windows

Cadence for Windows, in Kotlin and Compose Multiplatform for desktop. It runs the Android app's
screens from the shared module. YouTube's IFrame player runs in an offscreen Chromium (JCEF), and
each frame it paints is drawn by Compose like any other image, so the video can be scaled, moved,
rounded and blurred. Downloaded songs play in Chromium too, saved as Opus since its build has no
AAC. Escape and the mouse's back button go back. Sign-in isn't there yet.

With `--theatre-spike` (`.\gradlew.bat :desktop:run --args="--theatre-spike"`), it runs the
earlier test of Theatre Mode's look instead, with glass and the liquid lens over the video.

It's the `:desktop` module of the Gradle project in `android/`, beside the Android app (`:app`),
and uses the code they share (`:shared`).

## Building

It needs the **JetBrains Runtime with JCEF** (`jbrsdk_jcef`), which has Chromium built in, from
[JetBrains Runtime releases](https://github.com/JetBrains/JetBrainsRuntime/releases). Gradle must
run on it. Configuring the project also needs the Android SDK, as for the Android app. From
`android/`:

```
JAVA_HOME=/path/to/jbrsdk_jcef/Contents/Home ./gradlew :desktop:run       # macOS
$env:JAVA_HOME = "C:\path\to\jbrsdk_jcef"; .\gradlew.bat :desktop:run      # Windows (PowerShell)
```

`:desktop:createDistributable` builds the app with its runtime in `desktop/build/compose/binaries`.
`:shared:desktopTest` runs the shared code's tests. The app reads `YOUTUBE_API_KEY` and
`CADENCE_BUNDLE_IDENTIFIER` from `Config/Base.xcconfig` and the git-ignored `Config/Secrets.xcconfig`,
as the Android app does; without a key, Discover and Home ask for one.
The **Windows** GitHub workflow builds it on Windows and uploads it as a zip: unzip it and run
`Cadence.exe`.

## Keys in the Theatre spike

← → move the lens, Return presses, Space plays and pauses, M moves the video, B toggles the
top blur. The numbers at the bottom left show how many frames Chromium delivers each second,
how long copying one takes, and how many frames Compose draws.
