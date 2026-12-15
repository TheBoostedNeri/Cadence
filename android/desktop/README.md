# Cadence for Windows

Cadence for Windows, in Kotlin and Compose Multiplatform for desktop. It runs the Android app's
screens from the shared module. YouTube's IFrame player runs in an offscreen Chromium (JCEF), and
each frame it paints is drawn by Compose like any other image, so the video can be scaled, moved,
rounded and blurred. Downloaded songs play in Chromium too, saved as Opus since its build has no
AAC. Escape and the mouse's back button go back, and Space plays and pauses. The song shows in
Windows' media controls, which with the keyboard's media keys control Cadence wherever the focus
is, as with any player. The window opens where it
was last closed. Google sign-in opens in your browser and comes
back to the app on this PC.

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

`:desktop:createDistributable` builds the app with its runtime in `desktop/build/compose/binaries`:
a `Cadence` folder whose `Cadence.exe` runs as it is, with nothing to install. It can't be one
file, since Java and Chromium come with it (about 580 MB unpacked). `:desktop:packageMsi` builds
an installer of the same app, which installs it for the current user, without an administrator
prompt, in `%LOCALAPPDATA%`, with Start menu and desktop shortcuts and an uninstaller.
`:shared:desktopTest` and `:desktop:test` run the tests. The app reads `YOUTUBE_API_KEY` and
`CADENCE_BUNDLE_IDENTIFIER` from `Config/Base.xcconfig` and the git-ignored `Config/Secrets.xcconfig`,
as the Android app does; without a key, Discover and Home ask for one.

## Signing in

Windows can't receive the iPhone OAuth client's redirect, so the desktop app has its own client.
In the Google Cloud project with the YouTube Data API, under **APIs & Services → Credentials**,
create an **OAuth client ID** of type **Desktop app**, then add both values to
`Config/Secrets.xcconfig` and build again:

```
DESKTOP_GOOGLE_CLIENT_ID = 123-abc.apps.googleusercontent.com
DESKTOP_GOOGLE_CLIENT_SECRET = GOCSPX-...
```

Google issues desktop clients a secret but doesn't treat it as confidential in installed apps;
PKCE protects the sign-in. Connect opens Google in your browser, which then returns to a server
the app runs on `127.0.0.1` for that one redirect. The tokens are kept in
`%LOCALAPPDATA%\Cadence\Account`, encrypted for your Windows account with the Data Protection API.
## Releasing

`scripts/release-windows.ps1` (with `JAVA_HOME` and `ANDROID_HOME` set as above) builds
`dist/Cadence-<version>-Windows.msi` for `appVersion` in `desktop/build.gradle.kts` and points
`updates/windows.json` at it. Upload the MSI to the `v<version>` GitHub release, then get
`updates/windows.json` onto main: installed copies check it at launch and offer to update, and
Settings has Check Now.

The **Windows** GitHub workflow builds it on Windows and uploads both: `Cadence-Windows`, a zip
to unzip and run `Cadence.exe` from, and `Cadence-Windows-Installer`, the MSI.

## Keys in the Theatre spike

← → move the lens, Return presses, Space plays and pauses, M moves the video, B toggles the
top blur. The numbers at the bottom left show how many frames Chromium delivers each second,
how long copying one takes, and how many frames Compose draws.
