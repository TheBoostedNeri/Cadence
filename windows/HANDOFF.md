# Cadence for Windows: handoff

Context for picking up the Windows port on a Windows PC. Written 2026-12-15 at the end of a
session on the Mac.

## The goal

Port all of Cadence to Windows. Cadence already exists as:

- a SwiftUI app for iPhone, iPad and Mac (`Cadence/`, `project.yml`). The Mac app has
  **Theatre Mode** (`Cadence/Features/Theatre/`): a lean-back, console-style layout with Liquid
  Glass, a liquid lens that springs between items, a progressive top blur (Metal shader in
  `Cadence/DesignSystem/Components/VariableBlur.metal`), items feathering in, and springy scrolling.
- an Android app in Kotlin and Jetpack Compose (`android/`, about 11.7k lines, 67 files; 45 of
  them use no Android APIs).

## The decision: Compose Multiplatform for desktop

Chosen over WinUI 3 (C#) and a Tauri/web shell, mainly because of Theatre Mode's effects:

- Compose Desktop draws with Skia, which runs SkSL shaders, so the Metal shaders carry over
  almost line for line, and the lens and springs map closely to SwiftUI.
- WinUI's composition effects can't run custom shaders over what's behind them, so the lens and
  the progressive blur would be hard to rebuild.
- It shares Kotlin and Compose code with the Android app instead of starting a third codebase.

The risk was the YouTube video: an embedded Chromium usually renders as a native window, which
Compose can't clip, scale, animate or put glass over. The test on this branch addresses that.

## What's on this branch (`windows-spike`)

`windows/` is a standalone Gradle project, a test of Theatre Mode's look:

- `browser/Chromium.kt` starts JCEF from the **JetBrains Runtime with JCEF** (`jbrsdk_jcef`),
  offscreen only.
- `browser/OffscreenPlayer.kt` creates a browser with `CefRendering.CefRenderingWithHandler` and
  its own `CefRenderHandler`. `onPaint` copies each BGRA frame into a Skia `Bitmap`, which Compose
  draws as an `ImageBitmap`. Bitmaps are closed three frames later. The page talks back through
  `console.log("cadence:{json}")`, caught in `onConsoleMessage`. Commands go in through
  `executeJavaScript`.
- `browser/PlayerPage.kt` is the same IFrame player page as Android's `PlayerBridge`, served by a
  scheme handler at `https://com.nerijus.cadence/player.html`, the same origin as the Android app.
- `spike/Glass.kt`: a backdrop (the stage recorded into a `GraphicsLayer`, the pattern from
  Android's `BarBackdrop.kt`), frosted glass, the liquid lens (SkSL refraction shader) and the
  top blur (`variableBlur` ported to SkSL, two passes).
- `spike/TheatreSpike.kt` is the test screen: the video on a stage reaching behind a glass dock,
  moving to a corner on a spring, easing back when paused, the lens springing between dock
  buttons, and numbers in the bottom-left corner.
- `.github/workflows/windows.yml` builds it on `windows-latest` and uploads the
  **Cadence-Windows** artifact (`Cadence.exe` and its runtime).

Results on the Mac (M-series, Retina): the video played at 25–26 fps (its own frame rate) at
1904×1072, copying a frame took about 2–3 ms, and Compose held 61 fps with all the effects on.
The CI build passes. **Nobody has run it on Windows yet.**

## Building and running on Windows

1. Download and unpack the runtime (JBR 25.0.5.1, build 635.117):
   `https://cache-redirector.jetbrains.com/intellij-jbr/jbrsdk_jcef-25.0.5.1-windows-x64-b635.117.tar.gz`
   (its SHA-512 is at the same URL plus `.checksum`). Newer `jbrsdk_jcef` releases are on
   https://github.com/JetBrains/JetBrainsRuntime/releases.
2. In `windows\`: `set JAVA_HOME=C:\path\to\jbrsdk_jcef` then `gradlew.bat run`.
   `gradlew.bat createDistributable` builds `build\compose\binaries\main\app\Cadence\Cadence.exe`.
3. Press **D** (or set `CADENCE_DEMO=1`) to run the demo, which steps through everything by
   itself. Keys: ← → move the lens, Return presses, Space plays and pauses, M moves the video,
   B toggles the top blur.

## What to check on Windows

- YouTube plays at all in this Chromium (errors show in the middle of the video).
- The bottom-left numbers: video frames per second, copy time, Compose frames per second.
- Sharpness and speed at 125% and 150% display scaling (the frame is painted at the window's
  density in `VideoStage`).
- Whether the progressive blur, glass and lens look as they do on the Mac, and whether
  anything stutters while the video moves.

## Things learned the hard way

- **KCEF is deprecated** (its README says not to use it). Use JCEF from the JetBrains Runtime.
  Gradle must run on that runtime so the compiler sees the `jcef` module
  (`-Xadd-modules=jcef`).
- Compose's jlink step uses `--strip-native-commands`, which removes `jcef_helper.exe` from the
  runtime's `bin`. JCEF needs it there. `build.gradle.kts` copies it back after
  `createRuntimeImage`, and CI fails if it's missing.
- In Git Bash on Windows, `tar` reads `D:` in a path as a remote host: use `--force-local`.
- JBR's `CefSettings` has `cache_path` but no `root_cache_path`.
- `compose.desktop.currentOs` is deprecated in Compose Multiplatform 1.13. Depend on
  `org.jetbrains.compose.ui:ui` and `foundation` directly.
- Versions: Kotlin 2.4.21, Compose Multiplatform 1.13.0, Gradle 9.8.2 (same as `android/`).

## After the test: the rest of the port

1. Turn `android/` into Kotlin Multiplatform with a shared module (models, YouTube API client,
   iTunes catalog, lyrics, most screens) and a desktop target; fold `windows/` into it.
2. Windows replacements for what Android does natively:
   - Google sign-in: open the system browser and catch the redirect, through the iOS client's
     reversed-ID URL scheme registered with Windows, or a loopback redirect.
   - Settings and tokens: Windows Credential Manager instead of Android's storage.
   - Downloads: NewPipeExtractor is plain Java and works as it is. Local playback needs an
     audio player.
   - Media keys and Windows' media overlay (SMTC).
   - An installer (MSI through Compose's packaging) and updates.
3. Port Theatre Mode itself, then a Mac-style main window (sidebar and player bar).

## Setup and preferences

- Secrets come from `Config/Secrets.xcconfig` (git-ignored): `YOUTUBE_API_KEY`,
  `GOOGLE_CLIENT_ID`, `CADENCE_BUNDLE_IDENTIFIER`. Copy it to the PC; the test doesn't need it.
- **No Claude attribution** anywhere in this repo: no `Co-Authored-By: Claude` trailers in
  commits and no "Generated with Claude Code" lines in pull requests.
- Releases ship a Mac zip, an iOS IPA and an Android APK as a GitHub pre-release; a Windows
  build would join them.
