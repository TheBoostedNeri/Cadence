# Cadence for Windows

Cadence for Windows, in Kotlin and Compose Multiplatform for desktop. For now it's a test of
whether Theatre Mode's look can be carried over: YouTube's IFrame player runs in an offscreen
Chromium (JCEF), and each frame it paints is drawn by Compose like any other image, so the video
can be scaled, moved, rounded and blurred, with glass and the liquid lens over it.

## Building

It needs the **JetBrains Runtime with JCEF** (`jbrsdk_jcef`), which has Chromium built in, from
[JetBrains Runtime releases](https://github.com/JetBrains/JetBrainsRuntime/releases). Gradle must
run on it:

```
JAVA_HOME=/path/to/jbrsdk_jcef/Contents/Home ./gradlew run     # macOS
set JAVA_HOME=C:\path\to\jbrsdk_jcef && gradlew.bat run         # Windows
```

`./gradlew createDistributable` builds the app with its runtime in `build/compose/binaries`.
The **Windows** GitHub workflow builds it on Windows and uploads it as a zip: unzip it and run
`Cadence.exe`.

## Keys

← → move the lens, Return presses, Space plays and pauses, M moves the video, B toggles the
top blur. The numbers at the bottom left show how many frames Chromium delivers each second,
how long copying one takes, and how many frames Compose draws.
