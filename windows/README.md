# Cadence for Windows (WinUI 3)

A native Windows version of Cadence, written in C# with WinUI 3 and the Windows App SDK.
It replaces the Compose desktop app in `android/desktop` over time; that app and the
Android app are unchanged.

| Project | What's in it |
|---|---|
| `Cadence.Core` | Everything that isn't Windows UI: the build settings, the YouTube Data API client, song and title text rules, YouTube's player page and the queue (`PlayerController`). Ported from `android/shared`. Plain .NET 10, so its tests run anywhere. |
| `Cadence.Core.Tests` | xunit tests for the core. |
| `Cadence` | The WinUI app: the window, the pages, YouTube's player in WebView2 and Windows' media controls. |

## Build and run

You need the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`). Then, from `windows\`:

```powershell
dotnet test Cadence.Core.Tests
```

```powershell
dotnet run --project Cadence -p:Platform=x64
```

The app runs as a plain exe with the Windows App SDK built in (`WindowsPackageType=None`,
`WindowsAppSDKSelfContained=true`), so it doesn't need Developer Mode, a certificate or an
installed runtime. `winapp run` from the [WinApp CLI](https://learn.microsoft.com/windows/apps/dev-tools/winapp-cli/)
works too, and `winapp ui` can drive the running app: `winapp ui inspect -a Cadence`.

## Keys

The build embeds `Config/Base.xcconfig` and, when it exists, the git-ignored
`Config/Secrets.xcconfig`, the same files the iPhone and Android apps use. The app reads
`YOUTUBE_API_KEY` and `CADENCE_BUNDLE_IDENTIFIER`: the key is restricted to the iPhone app, so
every request names that app in `X-Ios-Bundle-Identifier`. Build again after changing them.
Settings shows whether a key was found.

## Signing in

Settings > Connect YouTube Account opens Google's page in the default browser. Google sends the
browser back to a one-time server on `http://127.0.0.1:<port>`, and the app trades the code for
tokens with PKCE, using the "Desktop app" OAuth client in `DESKTOP_GOOGLE_CLIENT_ID` and
`DESKTOP_GOOGLE_CLIENT_SECRET` (the same one the Compose app uses). The tokens are kept in
`%LOCALAPPDATA%\Cadence\GoogleAccount.dat`, encrypted for the Windows user (DPAPI). While
connected, requests use the account instead of the API key.

## How playback works

YouTube's IFrame player runs in a WebView2 that sits behind the pages. Its page is served
by the app itself from `https://com.nerijus.cadence/player.html` (WebView2's
`WebResourceRequested`), the embedding site the other apps use, and talks to the app with
`chrome.webview.postMessage`. When a music video is open in Now Playing, the WebView2 is moved
over the video's spot; otherwise it stays hidden and only plays sound.

Windows' media controls (the volume flyout, Quick Settings, the lock screen and the keyboard's
media keys) come from an idle `MediaPlayer`'s `SystemMediaTransportControls`. Chromium's own
media-key handling is turned off so the keys reach Cadence.

## What it has so far

- Home with the trending music chart for your region, and Play to play it in order.
- Search as you type, official songs first.
- Your library: playlists, liked songs and recently played.
- Discover, with the chart and genres.
- The player bar: play/pause (also Space), previous, next, seeking and volume.
- Now Playing with the artwork, or the video for music videos, synced lyrics and song/video
  switching. Esc closes it.
- Downloads for offline listening.
- Windows' media controls, and the window's size and place remembered.
- Google sign-in in your browser (Settings), with your channel shown there and your first name in Home's greeting.
- The installer and updates from the app's own releases.
- Theatre Mode (the Theatre button or Ctrl+T): a full-window view for the keyboard or a remote,
  with a drifting blurred-artwork backdrop, a liquid-glass top bar, a glass lens that glides
  between tiles, turnstile page turns and the stage for the playing song. Arrow keys move,
  Enter plays or opens, Alt+Enter opens a tile's menu, Ctrl+L opens the stage, Esc goes back
  (and out from Home), and Ctrl+T leaves it.

Checked on this PC with real keys: the chart loads, searching "daft punk one more time" finds
the official audio, playing it, seeking to 3:20 and skipping to the next song all keep playing,
a music video shows in Now Playing, and Windows lists Cadence as playing.

## Not yet

Everything the Compose app does is here now. "Music stops playing after fast forwarding" was
reported against the Compose app and hasn't been seen in this one.
