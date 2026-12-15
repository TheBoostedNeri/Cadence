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

`android/desktop/` (it was the standalone `windows/` project) is a test of Theatre Mode's look:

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
The CI build passes.

Results on Windows (2026-12-15, a laptop with a 240 Hz 2560×1600 screen): YouTube plays; 25–27
video frames a second; copying a frame takes 1.6–2.6 ms; Compose keeps up with the screen at
about 230–240 fps. The frame is painted one-to-one with the screen's pixels at both 125%
(1178×663) and 150% (1413×795). The glass, lens, top blur and the video's moves look as on the
Mac, with no stutter seen. YouTube shows English captions by default, and its own title and logo
for about 2 seconds when playback resumes, despite `controls: 0`.

## Building and running on Windows

1. Download and unpack the runtime (JBR 25.0.5.1, build 635.117):
   `https://cache-redirector.jetbrains.com/intellij-jbr/jbrsdk_jcef-25.0.5.1-windows-x64-b635.117.tar.gz`
   (its SHA-512 is at the same URL plus `.checksum`). Newer `jbrsdk_jcef` releases are on
   https://github.com/JetBrains/JetBrainsRuntime/releases.
2. Install the Android SDK (the project includes the Android app, so Gradle needs it to
   configure), with the `platforms/android-37.1` and `build-tools/37.0.0` packages.
3. In `android\` (PowerShell): `$env:JAVA_HOME = "C:\path\to\jbrsdk_jcef"`,
   `$env:ANDROID_HOME = "C:\path\to\Sdk"`, then `.\gradlew.bat :desktop:run`. `:desktop:createDistributable` builds
   `desktop\build\compose\binaries\main\app\Cadence\Cadence.exe`.
4. Press **D** (or set `CADENCE_DEMO=1`) to run the demo, which steps through everything by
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
- Compose builds the app's runtime with jlink, which leaves out Chromium's files in the runtime's
  `bin`: `jcef_helper.exe` (removed by `--strip-native-commands`), and `icudtl.dat`,
  `v8_context_snapshot.bin`, the `.pak` files and `locales\`, which no module lists. Without them
  the packaged `Cadence.exe` quits silently as it opens. `build.gradle.kts` copies them all back
  after `createRuntimeImage`, and CI fails if they're missing.
- In Git Bash on Windows, `tar` reads `D:` in a path as a remote host: use `--force-local`.
- JBR's `CefSettings` has `cache_path` but no `root_cache_path`.
- `compose.desktop.currentOs` is deprecated in Compose Multiplatform 1.13. Depend on
  `org.jetbrains.compose.ui:ui` and `foundation` directly.
- Versions: Kotlin 2.4.21, Compose Multiplatform 1.13.0, Gradle 9.8.2 (same as `android/`).

## After the test: the rest of the port

1. Turn `android/` into Kotlin Multiplatform with a shared module (models, YouTube API client,
   iTunes catalog, lyrics, most screens) and a desktop target; fold `windows/` into it.
   **Started** (see below).
2. Windows replacements for what Android does natively:
   - Google sign-in: open the system browser and catch the redirect, through the iOS client's
     reversed-ID URL scheme registered with Windows, or a loopback redirect.
   - Settings and tokens: Windows Credential Manager instead of Android's storage.
   - Downloads: NewPipeExtractor is plain Java and works as it is. Local playback needs an
     audio player.
   - Media keys and Windows' media overlay (SMTC). Done: see `WindowsMediaControls` below.
   - An installer (MSI through Compose's packaging) and updates. The MSI is done: per user (no
     administrator prompt, in `%LOCALAPPDATA%`), with Start menu and desktop shortcuts, and
     the workflow uploads it. The runtime is trimmed to the modules the app uses (see
     `modules(...)`); Chromium is most of what's left. Installing, upgrading and uninstalling
     it were tried on this PC (below).
     Updates are done too, like Sparkle's for the Mac: `scripts/release-windows.ps1` builds
     `dist/Cadence-<version>-Windows.msi` and writes `updates/windows.json` (version, URL, size,
     SHA-256); upload the MSI to the `v<version>` release and get the JSON onto main.
     `WindowsUpdater` checks it a few seconds after launch and asks; Settings has an Updates
     row (the shared `AppUpdates`, null on Android). An installed copy downloads the MSI (only
     from this repository's releases), checks size and hash, and a hidden PowerShell waits for
     Cadence to close, runs msiexec /passive and reopens it. A copy from the zip opens the
     release page instead. A real update ran on this PC: an installed 0.5.0 updated itself to
     0.5.1 from a local server and reopened, leaving one Cadence installed. The first try failed
     (error 1306) because Chromium's helpers outlived Cadence and held its files, and the failed
     install left the shortcuts behind after uninstalling; the script now also waits for every
     process run from the app's folder. That fix is tested with stand-ins, not in another real
     update. Run Cadence from the Start menu or a terminal when testing this: started from inside
     the Claude desktop app its files land in that app's private storage and msiexec fails (1622).
3. Port Theatre Mode itself, then a Mac-style main window (sidebar and player bar).

## The shared module so far

`android/` is one Gradle project: `:app` (Android), `:shared` (Kotlin Multiplatform, with
`android` and `jvm("desktop")` targets) and `:desktop`. Files kept their packages, so moving one
needs no import changes. Both targets are JVM, so common code uses the JDK (`java.net`, `java.io`).

- **In `shared/commonMain`**: nearly everything. Config, models, the API clients, matching,
  lyrics, the library, downloads, `PlayerController`, `AppSettings`, `AppContainer`, the design
  system, `CadenceApp` and every screen.
- **Seams**, each with an Android and a desktop side:
  - `AppContainer` is abstract. `AndroidAppContainer` (in `:app`) adds Custom Tab sign-in, the
    `ImageLoader`, background playback and the launcher icon for the chosen accent (through
    `AppSettings.onAccentChosen`). `DesktopAppContainer` (in `:desktop`) adds the desktop
    sign-in, the players and the updater.
  - `WebPlayer` hosts the `PlayerBridge` page and has a `Surface` composable to show the video.
    `AndroidWebPlayer` is the WebView that `PlayerController` used to make. `DesktopWebPlayer` loads
    the same page in offscreen Chromium, with a script that turns `CadencePlayer.post(json)` into a
    console message. The newest `Surface` on screen shows the video and sets the page's size.
  - `AudioFilePlayer` plays downloaded songs: `LocalAudioPlayer` on Android. On desktop,
    `DesktopAudioPlayer` uses an `<audio>` element in a small offscreen Chromium page, and
    `PlayerPage` serves the files from the app's origin with byte ranges, so seeking works.
    **The JetBrains Chromium plays no AAC**, only Opus, so `downloadFormats` and
    `downloadExtension` (in `platform/`) make desktop save Opus in WebM; Android keeps M4A.
  - `GoogleAccount` (with `AccessTokenProvider`) is the account as the screens see it. The shared
    `OAuthSession` does PKCE, the token exchange, refreshing and signing out; each platform brings
    the browser and a `TokenVault`. Android's `GoogleAuthService` keeps its Custom Tab and its
    Keystore store, with the same names and format, so phones stay signed in. Desktop's
    `DesktopGoogleAuth` opens the user's browser and takes the redirect on a `LoopbackRedirect`
    (`http://127.0.0.1:<port>`), with a "Desktop app" client (`DESKTOP_GOOGLE_CLIENT_ID` and
    `DESKTOP_GOOGLE_CLIENT_SECRET`). `FileTokenVault` encrypts the tokens with Windows' DPAPI,
    called through the JDK's foreign function API (`WindowsDataProtection`), in
    `%LOCALAPPDATA%\Cadence\Account`. On a Mac it writes an owner-only file for now; the Keychain
    would be better.
  - `Storage` and `KeyValueStore`. `AndroidStorage` keeps the same SharedPreferences names and
    `filesDir`, so data on phones stays put. `DesktopStorage` writes properties files in
    `%APPDATA%\Cadence`, with caches in `%LOCALAPPDATA%\Cadence`.
  - `ArtworkLoader` with `LocalArtworkLoader`, and `LocalAppScope`.
  - `platform/Platform.kt` has `expect` functions for what was Android-only in the screens: Back,
    sharing a link (copied to the clipboard on desktop), file sizes, relative times, the screen
    reader check, the notification permission, light system bar icons and whether layers can blur.
    So is the hero's progressive blur: the same SkSL runs in Android's `RuntimeShader` and in Skia
    on desktop. On desktop, Back is `DesktopBack`: Escape and the mouse's back button reach the
    newest enabled `BackHandler`. `VolumeSlider` is the phone's media volume on Android and the
    app's own volume (`DesktopVolume`) on desktop, for both players.
- **The desktop window** has the iPhone app's icon, flattened into
  `desktop/src/main/resources/icon/Cadence.svg` (the window's icon) and rendered with Skia into
  `desktop/icons/Cadence.ico` (the exe's; regenerate it if the SVG changes). `WindowsTitleBar`
  asks the Desktop Window Manager for the dark title bar while the app is dark.
  `WindowPlacement` saves the window's place, size and maximized state in
  `Settings/Window.properties` and reopens it there, unless that would be off every screen.
- **Windows' media controls**: `WindowsMediaControls` puts the song (title, artist, artwork,
  playing or paused, whether next and previous can go) in the System Media Transport Controls,
  the overlay with the volume and media keys, Quick Settings and the lock screen. Their buttons
  and the media keys come back to the player, the usual Windows way: to the app that played last.
  It calls WinRT through `WinRt`, a small COM layer over the JDK's foreign function API, on a
  thread of its own; the ButtonPressed handler is a hand-made COM object of upcall stubs.
  Chromium's own media session (`HardwareMediaKeyHandling`) is switched off: it would show
  YouTube's embed, with the video's title and no next or previous, since Chromium routes to the
  frame that plays, and a page can't take that over (tried: a silent player in the page made no
  session at all). Checked from outside with `GlobalSystemMediaTransportControlsSessionManager`
  in PowerShell: one Cadence session, with its title and artwork, and Next, Pause and Play from
  Windows reached the player; it was gone once the app closed. Media keys aren't pressed in the
  tests. Space plays and pauses when nothing focused took it.
- **The theme sets the text colour** to the background's, so text outside a `Surface` (onboarding)
  isn't black on black. On desktop it was; check onboarding on a phone too.
- **The desktop app's config**: `writeAppConfig` in `desktop/build.gradle.kts` writes
  `cadence-config.properties` from the same xcconfig files as Android's `BuildConfig`. The player
  origin is `https://com.nerijus.cadence`, the same as Android's.
- **org.json**: Android has its own, which differs from Maven's. The shared module's Android
  compile and the app exclude the Maven copy; only desktop ships it.
- **compileSdk is 37.1**: Compose Multiplatform 1.13 brings AndroidX Compose 1.13, which needs it.
  `minSdk` and `targetSdk` are unchanged.
- **Still in `:app`**: `MainActivity`, `AndroidAppContainer`, the launcher icons, sign-in,
  `ImageLoader`, `AndroidWebPlayer`, `LocalAudioPlayer` and background playback.
- **Checked on this PC**: `:shared:desktopTest`, `:shared:testAndroidHostTest`,
  `:app:assembleDebug`, `:app:assembleRelease` and `:desktop:createDistributable` pass. The desktop
  app and the packaged `Cadence.exe` open onboarding and Home (rail, mini player, sign-in hint).
  `DesktopAudioPlayer`, driven by a throwaway program with a 6-second Opus file, started at 2 s,
  seeked, paused, played, ended, and failed cleanly on a missing file. `DesktopBackTest` covers
  Back's order. Sign-in's tests: PKCE against RFC 7636's example, the loopback redirect with real
  HTTP requests, and DPAPI and the token file round-tripping (`:desktop:test`).
  With the keys in `Config/Secrets.xcconfig` (2026-12-15), in the packaged app: Home fills in
  with trending music and its video; search returns results; a result plays, with the mini
  player's progress moving; Now Playing shows the artwork, time, controls and volume; **Video**
  plays the official video from the song's position; Escape closes Now Playing and playback
  goes on. Signing in with the "Desktop app" client works.
  **Not checked**: the Android app on a phone after the move (sign-in included); hearing the
  sound and the volume change; relaunching and staying signed in; downloading a song on
  desktop; the mouse's back button in the window.
  **Seen**: YouTube's automatic captions show on the video; on bright artwork the glass Song /
  Video switch lets the artwork through, so "Video" is hard to read.

Next, for the desktop app:
1. Relaunch and check the account is kept, and that Home shows the account's music.
2. Download a song with downloads turned on in Settings, and play it offline.
3. Turn the captions off and make the Song / Video switch readable on bright artwork.

## Setup and preferences

- Secrets come from `Config/Secrets.xcconfig` (git-ignored): `YOUTUBE_API_KEY`,
  `GOOGLE_CLIENT_ID`, `CADENCE_BUNDLE_IDENTIFIER`, and for the desktop app
  `DESKTOP_GOOGLE_CLIENT_ID` and `DESKTOP_GOOGLE_CLIENT_SECRET`. Copy it to the PC; the test
  doesn't need it.
- **No Claude attribution** anywhere in this repo: no `Co-Authored-By: Claude` trailers in
  commits and no "Generated with Claude Code" lines in pull requests.
- Releases ship a Mac zip, an iOS IPA and an Android APK as a GitHub pre-release; a Windows
  build would join them.
