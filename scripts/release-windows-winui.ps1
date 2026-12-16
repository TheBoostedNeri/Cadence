# Builds the WinUI app's installer for release and points updates/windows-winui.json, its update
# feed, at it. The Compose app has its own (scripts/release-windows.ps1, updates/windows.json).
#
#   scripts/release-windows-winui.ps1
#
# Needs the .NET 10 SDK. The version is <Version> in windows/Directory.Build.props: bump it
# first, since the app only installs a newer version. Runs the tests, publishes the app trimmed
# for x64, makes dist/Cadence-WinUI-<version>.msi and writes its size and SHA-256 to
# updates/windows-winui.json, with a download from the GitHub release tagged winui-v<version>.
# Then:
#   1. Create or update that release and upload the MSI.
#   2. Get updates/windows-winui.json onto main. The app only sees the update once it's there.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$repoUrl = 'https://github.com/TheBoostedNeri/Cadence'

$props = Get-Content windows/Directory.Build.props -Raw
if ($props -notmatch '<Version>([0-9.]+)</Version>') { throw "Couldn't read <Version> from windows/Directory.Build.props" }
$version = $Matches[1]

$feedPath = 'updates/windows-winui.json'
if (Test-Path $feedPath) {
    $published = (Get-Content $feedPath -Raw | ConvertFrom-Json).version
    if ([version]$published -ge [version]$version) {
        throw "$feedPath already has $published. Bump <Version> in windows/Directory.Build.props first."
    }
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Write-Host "Testing..."
dotnet test windows/Cadence.Core.Tests
if ($LASTEXITCODE -ne 0) { throw 'The tests failed.' }

$publish = Join-Path (Get-Location) 'windows/artifacts/publish'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
Write-Host "Publishing Cadence $version for Windows..."
dotnet publish windows/Cadence -c Release -p:Platform=x64 -r win-x64 -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }

Write-Host "Building the installer..."
# Rebuild: WiX's up-to-date check misses a new version in the file name.
dotnet build windows/Installer -c Release -t:Rebuild "-p:PublishDir=$publish\" "-p:ProductVersion=$version"
if ($LASTEXITCODE -ne 0) { throw 'The installer build failed.' }

$name = "Cadence-WinUI-$version.msi"
$built = "windows/Installer/bin/x64/Release/$name"
if (-not (Test-Path $built)) { throw "The build made no $built." }
New-Item -ItemType Directory -Force dist | Out-Null
Copy-Item $built "dist/$name" -Force
$file = Get-Item "dist/$name"
$sha256 = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()

New-Item -ItemType Directory -Force updates | Out-Null
$feed = [ordered]@{
    version = $version
    url = "$repoUrl/releases/download/winui-v$version/$name"
    size = $file.Length
    sha256 = $sha256
    notes = "$repoUrl/releases/tag/winui-v$version"
}
# UTF-8 without a byte order mark, as the app reads it.
[IO.File]::WriteAllText((Join-Path (Get-Location) $feedPath), ($feed | ConvertTo-Json) + "`n", [Text.UTF8Encoding]::new($false))

Write-Host ''
Write-Host "Made dist/$name and pointed $feedPath at it."
Write-Host "Next: upload the MSI to the winui-v$version release, then get $feedPath onto main."
