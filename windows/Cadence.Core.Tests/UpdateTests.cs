using System.Net;
using System.Security.Cryptography;
using Cadence.Core.Updates;

namespace Cadence.Core.Tests;

public class UpdateTests
{
    private const string Prefix = "https://github.com/TheBoostedNeri/Cadence/releases/download/";
    private static readonly byte[] Installer = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly string InstallerHash = Convert.ToHexStringLower(SHA256.HashData(Installer));

    private static string Feed(string version = "0.7.0", string? url = null, long? size = null, string? sha = null) =>
        $$"""
        {"version": "{{version}}", "url": "{{url ?? Prefix + "winui-v" + version + "/Cadence-WinUI-" + version + ".msi"}}",
         "size": {{size ?? Installer.Length}}, "sha256": "{{sha ?? InstallerHash}}",
         "notes": "https://github.com/TheBoostedNeri/Cadence/releases/tag/winui-v{{version}}"}
        """;

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }

    private static HttpClient Serving(string? feed, byte[]? installer = null) => new(new Server(request =>
        request.RequestUri!.AbsolutePath.EndsWith(".msi")
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(installer ?? Installer) }
            : feed is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(feed) }));

    [Fact]
    public void ReadsOnlyReleasesFromThisRepository()
    {
        var release = WindowsRelease.Parse(Feed());
        Assert.NotNull(release);
        Assert.Equal("0.7.0", release.Version);
        Assert.StartsWith("https://github.com/TheBoostedNeri/Cadence/releases/tag/", release.Notes);

        Assert.Null(WindowsRelease.Parse(Feed(url: "https://example.com/Cadence.msi")));
        Assert.Null(WindowsRelease.Parse(Feed(url: Prefix + "v1/Cadence.exe")));
        Assert.Null(WindowsRelease.Parse(Feed(sha: "abc")));
        Assert.Null(WindowsRelease.Parse(Feed(size: 0)));
        Assert.Null(WindowsRelease.Parse(Feed(version: "soon")));
        Assert.Null(WindowsRelease.Parse("not json"));
        Assert.Null(WindowsRelease.Parse("{}"));
    }

    [Theory]
    [InlineData("0.7.0", "0.6.0", true)]
    [InlineData("0.10.0", "0.9.1", true)]
    [InlineData("v0.6.1", "0.6", true)]
    [InlineData("0.6.0", "0.6", false)]
    [InlineData("0.5.9", "0.6.0", false)]
    [InlineData("0.7.0", "dev", false)]
    public void ComparesVersionsAsNumbers(string release, string current, bool isNewer) =>
        Assert.Equal(isNewer, new WindowsRelease(release, Prefix + "Cadence.msi", 1, InstallerHash, null).IsNewerThan(current));

    [Fact]
    public async Task OffersNewerReleasesAndOnlyInstalledCopiesInstallThem()
    {
        using var temp = new TempStorage();
        var installed = new WindowsUpdater("0.6.0", Serving(Feed()), temp.Directory, isInstalled: true);
        await installed.CheckAsync();
        Assert.Equal(new UpdateState.Available("0.7.0", true), installed.State);

        string? opened = null;
        var unzipped = new WindowsUpdater("0.6.0", Serving(Feed()), temp.Directory, isInstalled: false) { OpenPage = url => opened = url };
        await unzipped.CheckAsync();
        await unzipped.InstallAsync();
        Assert.Equal("https://github.com/TheBoostedNeri/Cadence/releases/tag/winui-v0.7.0", opened);

        var current = new WindowsUpdater("0.7.0", Serving(Feed()), temp.Directory, isInstalled: true);
        await current.CheckAsync();
        Assert.IsType<UpdateState.UpToDate>(current.State);

        var noFeed = new WindowsUpdater("0.6.0", Serving(null), temp.Directory, isInstalled: true);
        await noFeed.CheckAsync();
        Assert.IsType<UpdateState.UpToDate>(noFeed.State);
    }

    [Fact]
    public async Task InstallsOnlyAnInstallerThatMatchesItsRelease()
    {
        using var temp = new TempStorage();
        string? started = null;
        var restarted = false;
        var updater = new WindowsUpdater("0.6.0", Serving(Feed()), temp.Directory, isInstalled: true)
        {
            StartInstaller = path => started = path,
            Restart = () => restarted = true,
        };
        await updater.CheckAsync();
        await updater.InstallAsync();
        Assert.True(restarted);
        Assert.Equal(Installer, File.ReadAllBytes(started!));
        Assert.IsType<UpdateState.Installing>(updater.State);

        var tampered = new WindowsUpdater("0.6.0", Serving(Feed(), installer: [9, 9, 9, 9, 9, 9, 9, 9]), Path.Combine(temp.Directory, "other"), isInstalled: true)
        {
            StartInstaller = _ => Assert.Fail("A tampered installer was started."),
        };
        await tampered.CheckAsync();
        await tampered.InstallAsync();
        Assert.IsType<UpdateState.Failed>(tampered.State);
        Assert.Empty(Directory.GetFiles(Path.Combine(temp.Directory, "other")));
    }

    [Fact]
    public void TheInstallerScriptWaitsInstallsAndReopens()
    {
        var script = WindowsUpdater.InstallerScript(1234, @"C:\Users\O'Neil\Updates\Cadence-0.7.0.msi", @"C:\Users\O'Neil\Updates\install.log", @"C:\Users\O'Neil\AppData\Local\Programs\Cadence\Cadence.exe");
        Assert.Contains("Wait-Process -Id 1234", script);
        Assert.Contains(@"'C:\Users\O''Neil\AppData\Local\Programs\Cadence\'", script);
        Assert.Contains(@"'/i', ('""' + 'C:\Users\O''Neil\Updates\Cadence-0.7.0.msi' + '""')", script);
        Assert.Contains("'/passive'", script);
        Assert.EndsWith(@"Start-Process 'C:\Users\O''Neil\AppData\Local\Programs\Cadence\Cadence.exe'", script);
    }

    [Fact]
    public void OnlyTheCopyInTheInstallFolderCountsAsInstalled()
    {
        Assert.True(WindowsUpdater.IsInstalledCopy(@"C:\Users\A\AppData\Local\Programs\Cadence\Cadence.exe", @"C:\Users\A\AppData\Local\Programs\Cadence"));
        Assert.True(WindowsUpdater.IsInstalledCopy(@"C:\Users\A\AppData\Local\Programs\cadence\Cadence.exe", @"C:\Users\A\AppData\Local\Programs\Cadence\"));
        Assert.False(WindowsUpdater.IsInstalledCopy(@"C:\Users\A\Downloads\Cadence\Cadence.exe", @"C:\Users\A\AppData\Local\Programs\Cadence"));
        Assert.False(WindowsUpdater.IsInstalledCopy(null, @"C:\Users\A\AppData\Local\Programs\Cadence"));
    }
}
