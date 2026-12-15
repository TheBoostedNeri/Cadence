# Builds the Windows installer for release and points updates/windows.json, the Windows app's
# update feed, at it.
#
#   scripts/release-windows.ps1
#
# Run it on Windows with JAVA_HOME set to the JetBrains Runtime with JCEF and ANDROID_HOME to the
# Android SDK (see android/desktop/README.md). The version is appVersion in
# android/desktop/build.gradle.kts: bump it first, since the app only installs a newer version.
# Makes dist/Cadence-<version>-Windows.msi and writes its size and SHA-256 to updates/windows.json,
# with a download from the GitHub release tagged v<version>. Then:
#   1. Create or update that release and upload the MSI.
#   2. Get updates/windows.json onto main. Windows apps only see the update once it's there.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$repoUrl = 'https://github.com/TheBoostedNeri/Cadence'

$gradle = Get-Content android/desktop/build.gradle.kts -Raw
if ($gradle -notmatch 'val appVersion = "([0-9.]+)"') { throw "Couldn't read appVersion from android/desktop/build.gradle.kts" }
$version = $Matches[1]

$feedPath = 'updates/windows.json'
if (Test-Path $feedPath) {
    $published = (Get-Content $feedPath -Raw | ConvertFrom-Json).version
    if ([version]$published -ge [version]$version) {
        throw "updates/windows.json already has $published. Bump appVersion in android/desktop/build.gradle.kts first."
    }
}
if (-not $env:JAVA_HOME) { throw 'Set JAVA_HOME to the JetBrains Runtime with JCEF.' }

Write-Host "Building Cadence $version for Windows..."
Push-Location android
try {
    & .\gradlew.bat --no-daemon :desktop:test :desktop:packageMsi
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
} finally {
    Pop-Location
}

$built = "android/desktop/build/compose/binaries/main/msi/Cadence-$version.msi"
if (-not (Test-Path $built)) { throw "The build made no $built." }
$name = "Cadence-$version-Windows.msi"
New-Item -ItemType Directory -Force dist | Out-Null
Copy-Item $built "dist/$name" -Force
$file = Get-Item "dist/$name"
$sha256 = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()

New-Item -ItemType Directory -Force updates | Out-Null
$feed = [ordered]@{
    version = $version
    url = "$repoUrl/releases/download/v$version/$name"
    size = $file.Length
    sha256 = $sha256
    notes = "$repoUrl/releases/tag/v$version"
}
# UTF-8 without a byte order mark, as the app reads it.
[IO.File]::WriteAllText((Join-Path (Get-Location) $feedPath), ($feed | ConvertTo-Json) + "`n", [Text.UTF8Encoding]::new($false))

Write-Host ''
Write-Host "Made dist/$name and pointed updates/windows.json at it."
Write-Host "Next: upload the MSI to the v$version release, then get updates/windows.json onto main."
