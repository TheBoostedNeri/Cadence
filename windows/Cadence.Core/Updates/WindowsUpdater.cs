using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cadence.Core.Models;

namespace Cadence.Core.Updates;

/// <summary>
/// The newest release of this WinUI app, as <c>updates/windows-winui.json</c> on main describes it,
/// which <c>scripts/release-windows-winui.ps1</c> writes. A feed of its own: the Compose app's
/// <c>updates/windows.json</c> points at that app's installer.
/// <code>
/// {"version": "0.6.0", "url": "https://github.com/…/releases/download/winui-v0.6.0/Cadence-WinUI-0.6.0.msi",
///  "size": 90000000, "sha256": "…", "notes": "https://github.com/…/releases/tag/winui-v0.6.0"}
/// </code>
/// </summary>
public sealed partial record WindowsRelease(string Version, string Url, long Size, string Sha256, string? Notes)
{
    public const string FeedUrl = "https://raw.githubusercontent.com/TheBoostedNeri/Cadence/main/updates/windows-winui.json";

    /// <summary>Installers only come from this repository's releases.</summary>
    public const string DownloadPrefix = "https://github.com/TheBoostedNeri/Cadence/releases/download/";
    private const string PagePrefix = "https://github.com/TheBoostedNeri/Cadence/releases/";

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Pattern();

    /// <summary>The release the feed describes, or null if it's unreadable or points anywhere else.</summary>
    public static WindowsRelease? Parse(string json, string downloadPrefix = DownloadPrefix)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var body = document.RootElement;
            var notes = body.TryGetProperty("notes", out var notesElement) ? notesElement.GetString()?.Trim() : null;
            var release = new WindowsRelease(
                body.GetProperty("version").GetString()!.Trim(),
                body.GetProperty("url").GetString()!.Trim(),
                body.GetProperty("size").GetInt64(),
                body.GetProperty("sha256").GetString()!.Trim().ToLowerInvariant(),
                notes is not null && notes.StartsWith(PagePrefix, StringComparison.Ordinal) ? notes : null);
            var isValid = release.Url.StartsWith(downloadPrefix, StringComparison.Ordinal)
                && release.Url.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
                && release.Size > 0
                && Sha256Pattern().IsMatch(release.Sha256)
                && AppVersion.Parse(release.Version) is not null;
            return isValid ? release : null;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or NullReferenceException)
        {
            return null;
        }
    }

    /// <summary>Whether this release is newer than <paramref name="current"/>.</summary>
    public bool IsNewerThan(string current) =>
        AppVersion.Parse(Version) is { } release && AppVersion.Parse(current) is { } installed && release.CompareTo(installed) > 0;
}

/// <summary>A version such as <c>0.5.0</c>, compared part by part as numbers.</summary>
public sealed class AppVersion(IReadOnlyList<int> parts) : IComparable<AppVersion>
{
    public static AppVersion? Parse(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith('v')) trimmed = trimmed[1..];
        var parts = new List<int>();
        foreach (var part in trimmed.Split('.'))
        {
            if (!int.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)) return null;
            parts.Add(number);
        }
        return parts.Count > 0 ? new AppVersion(parts) : null;
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null) return 1;
        for (var index = 0; index < Math.Max(parts.Count, other.Parts.Count); index++)
        {
            var difference = (index < parts.Count ? parts[index] : 0).CompareTo(index < other.Parts.Count ? other.Parts[index] : 0);
            if (difference != 0) return difference;
        }
        return 0;
    }

    private IReadOnlyList<int> Parts => parts;
}

public abstract record UpdateState
{
    public sealed record Idle : UpdateState;
    public sealed record Checking : UpdateState;
    public sealed record UpToDate : UpdateState;
    /// <summary><paramref name="CanInstall"/>: an installed copy installs it; a copy run from
    /// anywhere else opens the release's page.</summary>
    public sealed record Available(string Version, bool CanInstall) : UpdateState;
    /// <summary><paramref name="Fraction"/>: 0 to 1, once known.</summary>
    public sealed record Downloading(string Version, double? Fraction) : UpdateState;
    public sealed record Installing(string Version) : UpdateState;
    public sealed record Failed(string Message) : UpdateState;
}

/// <summary>
/// Keeps the app up to date from its release feed, as the Compose app's WindowsUpdater does. An
/// installed copy downloads the new MSI, checks its size and SHA-256 against the feed, and
/// restarts into it: a hidden PowerShell waits for Cadence to close, runs the installer (per
/// user, so without an administrator prompt) and opens Cadence again. A copy run from anywhere
/// else opens the release's page instead.
/// </summary>
public sealed class WindowsUpdater(
    string currentVersion,
    HttpClient http,
    /// <summary>Where downloads wait to be installed.</summary>
    string directory,
    /// <summary>Whether this copy was installed by the MSI.</summary>
    bool isInstalled,
    string feedUrl = WindowsRelease.FeedUrl,
    string downloadPrefix = WindowsRelease.DownloadPrefix) : Observable
{
    private Task? _work;

    public string CurrentVersion => currentVersion;

    public UpdateState State { get; private set => Set(ref field, value); } = new UpdateState.Idle();

    public WindowsRelease? Release { get; private set; }

    /// <summary>Starts the installer once the app closes. Given the installer's path.</summary>
    public Action<string>? StartInstaller { get; set; }
    /// <summary>Closes the app, the same way as closing its window, so the installer can replace it.</summary>
    public Action? Restart { get; set; }
    /// <summary>Opens a release's page, for a copy that can't install it.</summary>
    public Action<string>? OpenPage { get; set; }

    public Task CheckAsync() => CheckAsync(quietly: false);

    /// <summary>Checks without reporting a failure, as at launch, when nobody asked.</summary>
    public Task CheckQuietlyAsync() => CheckAsync(quietly: true);

    private Task CheckAsync(bool quietly)
    {
        if (_work is { IsCompleted: false }) return _work;
        if (!quietly) State = new UpdateState.Checking();
        return _work = Check();

        async Task Check()
        {
            try
            {
                var found = await FetchReleaseAsync();
                Release = found;
                State = found is not null && found.IsNewerThan(currentVersion)
                    ? new UpdateState.Available(found.Version, isInstalled)
                    : new UpdateState.UpToDate();
            }
            catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException)
            {
                State = quietly ? new UpdateState.Idle() : new UpdateState.Failed("Couldn't check for updates. Check your connection and try again.");
            }
        }
    }

    public Task InstallAsync()
    {
        if (Release is not { } release || State is not UpdateState.Available || _work is { IsCompleted: false }) return Task.CompletedTask;
        if (!isInstalled)
        {
            OpenPage?.Invoke(release.Notes ?? release.Url);
            return Task.CompletedTask;
        }
        State = new UpdateState.Downloading(release.Version, null);
        return _work = Install();

        async Task Install()
        {
            try
            {
                var progress = new Progress<double>(fraction => State = new UpdateState.Downloading(release.Version, fraction));
                var installer = await DownloadAsync(release, progress);
                State = new UpdateState.Installing(release.Version);
                StartInstaller?.Invoke(installer);
                Restart?.Invoke();
            }
            catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
            {
                State = new UpdateState.Failed(error is IOException { Message.Length: > 0 } ? error.Message : "The update couldn't be downloaded.");
            }
        }
    }

    /// <summary>Deletes installers left from an earlier update, once it's installed.</summary>
    public void RemoveOldDownloads()
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.GetFiles(directory))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private async Task<WindowsRelease?> FetchReleaseAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, feedUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", $"Cadence/{currentVersion} (Windows)");
        using var response = await http.SendAsync(request);
        return (int)response.StatusCode switch
        {
            200 => WindowsRelease.Parse(await response.Content.ReadAsStringAsync(), downloadPrefix),
            // No release published yet.
            404 => null,
            var status => throw new HttpRequestException($"Update feed: HTTP {status}"),
        };
    }

    internal async Task<string> DownloadAsync(WindowsRelease release, IProgress<double> progress)
    {
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, $"Cadence-{release.Version}.msi");
        var part = target + ".part";
        using var request = new HttpRequestMessage(HttpMethod.Get, release.Url);
        request.Headers.TryAddWithoutValidation("User-Agent", $"Cadence/{currentVersion} (Windows)");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if ((int)response.StatusCode != 200) throw new IOException($"The update couldn't be downloaded (HTTP {(int)response.StatusCode}).");
        await using (var input = await response.Content.ReadAsStreamAsync())
        await using (var output = File.Create(part))
        {
            var buffer = new byte[1 << 16];
            long total = 0;
            var reported = -1;
            int count;
            while ((count = await input.ReadAsync(buffer)) > 0)
            {
                total += count;
                if (total > release.Size) throw new IOException("The update is larger than expected.");
                await output.WriteAsync(buffer.AsMemory(0, count));
                var percent = (int)(total * 100 / release.Size);
                if (percent == reported) continue;
                reported = percent;
                progress.Report((double)total / release.Size);
            }
        }
        if (new FileInfo(part).Length != release.Size || Sha256Of(part) != release.Sha256)
        {
            File.Delete(part);
            throw new IOException("The update didn't match its release, so it wasn't installed. Try again later.");
        }
        File.Move(part, target, overwrite: true);
        return target;
    }

    /// <summary>The SHA-256 of a file, in lowercase hex.</summary>
    public static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>
    /// Waits for process <paramref name="pid"/> (Cadence) to close, installs <paramref name="installer"/>
    /// with the installer's own progress window and no questions, logging to <paramref name="log"/>,
    /// then opens <paramref name="app"/> again.
    /// </summary>
    public static string InstallerScript(int pid, string installer, string log, string app)
    {
        static string Literal(string text) => "'" + text.Replace("'", "''") + "'";
        // msiexec takes one command line; each path goes in double quotes inside it.
        static string QuotedPath(string path) => "('\"' + " + Literal(path) + " + '\"')";
        var folder = Path.GetDirectoryName(Path.GetFullPath(app))! + Path.DirectorySeparatorChar;
        return string.Join("\n",
            $"Wait-Process -Id {pid} -Timeout 60 -ErrorAction SilentlyContinue",
            // WebView2's processes run from the app's folder and can outlive Cadence for a few
            // seconds; while they hold its files the installer fails (error 1306).
            $"$folder = {Literal(folder)}",
            "$until = (Get-Date).AddSeconds(30)",
            "while ((Get-Date) -lt $until -and (Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith($folder, [StringComparison]::OrdinalIgnoreCase) })) { Start-Sleep -Milliseconds 500 }",
            $"Start-Process 'msiexec.exe' -Wait -ArgumentList @('/i', {QuotedPath(installer)}, '/passive', '/norestart', '/l*v', {QuotedPath(log)})",
            $"Start-Process {Literal(app)}");
    }

    /// <summary>Runs a script in a hidden PowerShell that outlives Cadence.</summary>
    public static void RunPowerShell(string script)
    {
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-EncodedCommand", encoded }) start.ArgumentList.Add(argument);
        Process.Start(start);
    }

    /// <summary>Whether this copy runs from where the MSI installs it, rather than from a build or
    /// an unzipped folder: only an installed copy installs updates, which would otherwise land
    /// beside it as a second copy.</summary>
    public static bool IsInstalledCopy(string? executable, string installDirectory)
    {
        if (executable is null) return false;
        var folder = Path.GetDirectoryName(Path.GetFullPath(executable));
        return string.Equals(folder?.TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(installDirectory).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }
}
