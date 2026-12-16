using Cadence.Core.Models;
using Cadence.Core.Playback;

namespace Cadence.Core.Tests;

public class QueueTests
{
    private sealed class FakePage : IPlayerPage
    {
        public List<string> Scripts { get; } = [];
        public void LoadPage() { }
        public void Evaluate(string script) => Scripts.Add(script);
    }

    private sealed class FakeAudio : IAudioFilePlayer
    {
        public event Action<AudioFileEvent>? Event;
        public string? Loaded { get; private set; }
        public bool Stopped { get; private set; }
        public void Load(string path, double startingAt, bool autoplay) { Loaded = path; Stopped = false; }
        public void Play() { }
        public void Pause() { }
        public void Seek(double seconds) { }
        public void SetVolume(int percent) { }
        public void Stop() => Stopped = true;
        public void Raise(AudioFileEvent audioEvent) => Event?.Invoke(audioEvent);
    }

    private static Track Song(string id, string? title = null) => new(id, title ?? $"Song {id}", "Artist", null, null, 200);

    private static Track CatalogSong(string catalogId, string title) =>
        new(catalogId, title, "Band", null, null, 200, AppleCatalogId: catalogId, NeedsYouTubeMatch: true);

    private static (PlayerController Player, FakePage Page) Ready(PlayerController? player = null, FakePage? page = null)
    {
        page ??= new FakePage();
        player ??= new PlayerController(page);
        player.Handle(new PlayerMessage.Ready());
        return (player, page);
    }

    private static string[] Ids(PlayerController player) => player.Queue.Select(track => track.Id).ToArray();

    [Fact]
    public void PlayNextAndPlayLastQueueAroundTheCurrentSong()
    {
        var (player, _) = Ready();
        player.Play([Song("aaa"), Song("bbb")]);
        player.PlayNext(Song("nxt"));
        player.PlayLast(Song("lst"));
        Assert.Equal(["aaa", "nxt", "bbb", "lst"], Ids(player));
        Assert.Equal(["nxt", "bbb", "lst"], player.Upcoming.Select(item => item.Track.Id));
    }

    [Fact]
    public void UpNextCanBeReorderedTrimmedAndCleared()
    {
        var (player, _) = Ready();
        player.Play([Song("aaa"), Song("bbb"), Song("ccc"), Song("ddd")]);
        player.MoveUpNext(2, 0);
        Assert.Equal(["aaa", "ddd", "bbb", "ccc"], Ids(player));
        player.RemoveQueued(2);
        Assert.Equal(["aaa", "ddd", "ccc"], Ids(player));
        player.PlayNext(queuedAt: 2);
        Assert.Equal(["aaa", "ccc", "ddd"], Ids(player));
        player.ClearUpNext();
        Assert.Equal(["aaa"], Ids(player));
        Assert.Empty(player.Upcoming);
    }

    [Fact]
    public void CopiesOfASongHaveTheirOwnKeys()
    {
        var (player, _) = Ready();
        player.Play([Song("aaa"), Song("bbb"), Song("bbb")]);
        Assert.Equal(["bbb#0", "bbb#1"], player.Upcoming.Select(item => item.Key));
    }

    [Fact]
    public void ShuffleKeepsTheCurrentSongAndUnshufflePutsTheOrderBack()
    {
        var (player, _) = Ready();
        var songs = Enumerable.Range(0, 30).Select(index => Song($"s{index:00}")).ToList();
        player.Play(songs, 5);
        player.ToggleShuffle();
        Assert.True(player.IsShuffled);
        Assert.Equal(5, player.CurrentIndex);
        Assert.Equal(songs.Take(6).Select(track => track.Id), Ids(player).Take(6));
        Assert.Equal(songs.Skip(6).Select(track => track.Id).Order(), Ids(player).Skip(6).Order());

        player.Next();
        var playing = player.CurrentTrack!.Id;
        player.ToggleShuffle();
        Assert.False(player.IsShuffled);
        Assert.Equal(songs.Select(track => track.Id), Ids(player));
        Assert.Equal(playing, player.CurrentTrack!.Id);
    }

    [Fact]
    public void RepeatCyclesAndLoops()
    {
        var (player, page) = Ready();
        player.Play([Song("aaa"), Song("bbb")]);
        player.Next();
        Assert.False(player.HasNext);
        player.CycleRepeatMode();
        Assert.Equal(RepeatMode.All, player.RepeatMode);
        Assert.True(player.HasNext);
        player.Handle(new PlayerMessage.StateChange(PlayerState.Ended));
        Assert.Equal("aaa", player.CurrentTrack!.Id);

        player.CycleRepeatMode();
        Assert.Equal(RepeatMode.One, player.RepeatMode);
        page.Scripts.Clear();
        player.Handle(new PlayerMessage.StateChange(PlayerState.Ended));
        Assert.Equal("aaa", player.CurrentTrack!.Id);
        Assert.Contains(page.Scripts, script => script.Contains("'aaa'"));
        player.CycleRepeatMode();
        Assert.Equal(RepeatMode.Off, player.RepeatMode);
    }

    [Fact]
    public async Task CatalogSongsFindTheirVideoBeforePlaying()
    {
        var (player, page) = Ready();
        var gate = new TaskCompletionSource();
        player.MatchYouTubeVideo = async (track, _) =>
        {
            await gate.Task;
            return track.Matched("dQw4w9WgXcQ");
        };
        player.Play([CatalogSong("111", "Song")]);
        Assert.Equal(PlaybackStatus.Loading, player.Status);
        Assert.DoesNotContain(page.Scripts, script => script.Contains("loadVideoById"));
        // The previous video's events are stale while the match is found.
        player.Handle(new PlayerMessage.Error(150));
        Assert.Equal(PlaybackStatus.Loading, player.Status);

        gate.SetResult();
        await WaitUntil(() => page.Scripts.Any(script => script.Contains("'dQw4w9WgXcQ'")));
        Assert.Equal("dQw4w9WgXcQ", player.CurrentTrack!.Id);
        Assert.Equal("111", player.CurrentTrack.AppleCatalogId);
        Assert.False(player.CurrentTrack.NeedsYouTubeMatch);
    }

    [Fact]
    public async Task ASongWithoutAVideoFails()
    {
        var (player, _) = Ready();
        player.MatchYouTubeVideo = (_, _) => Task.FromException<Track>(AppError.Playback(PlaybackFailure.NoYouTubeMatch));
        player.Play([CatalogSong("111", "Song")]);
        await WaitUntil(() => player.Status == PlaybackStatus.Failed);
        Assert.Equal("Not on YouTube", player.Error!.Title);
    }

    [Fact]
    public async Task AutoplayAddsSimilarSongsAfterTheUsersAndTakesThemBackWhenTurnedOff()
    {
        var saved = new List<bool>();
        var page = new FakePage();
        var (player, _) = Ready(new PlayerController(page, isAutoplayEnabled: true, saveAutoplay: saved.Add), page);
        player.FindAutoplayTracks = (_, _) => Task.FromResult<IReadOnlyList<Track>>(
            [CatalogSong("1", "Song aaa"), CatalogSong("2", "Fresh One"), CatalogSong("3", "Fresh Two")]);
        player.Play([Song("aaa"), Song("bbb")]);
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        await WaitUntil(() => player.AutoplayCount > 0);

        // "Song aaa" is already queued, so it's skipped.
        Assert.Equal(["aaa", "bbb", "2", "3"], Ids(player));
        Assert.Equal(["bbb"], player.Upcoming.Select(item => item.Track.Id));
        Assert.Equal(["2", "3"], player.AutoplayUpcoming.Select(item => item.Track.Id));

        // The user's songs go before Autoplay's.
        player.PlayLast(Song("lst"));
        Assert.Equal(["aaa", "bbb", "lst", "2", "3"], Ids(player));

        player.ToggleAutoplay();
        Assert.Equal(["aaa", "bbb", "lst"], Ids(player));
        Assert.Equal([false], saved);
    }

    [Fact]
    public async Task TheSongAndVideoSwitchCarriesOnFromTheSameMoment()
    {
        var (player, page) = Ready();
        player.FindOtherVersion = (track, wantsVideo, _) =>
            Task.FromResult(new Track("mvmvmvmvmvm", "Song (Official Video)", "Artist", null, null, 230, Kind: VideoKind.MusicVideo));
        var started = new List<string>();
        player.TrackStarted += track => started.Add(track.Id);
        player.Play([Song("aaa"), Song("bbb")]);
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        player.Handle(new PlayerMessage.Progress(42, 200));

        await player.SwitchVersionAsync(toVideo: true);

        Assert.Equal(["mvmvmvmvmvm", "bbb"], Ids(player));
        Assert.Contains(page.Scripts, script => script.Contains("'mvmvmvmvmvm', startSeconds: 42"));
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        Assert.Equal(["aaa"], started);
    }

    [Fact]
    public void DownloadedSongsPlayFromTheirFile()
    {
        var page = new FakePage();
        var audio = new FakeAudio();
        var (player, _) = Ready(new PlayerController(page, audio), page);
        player.DownloadedAudio = id => id == "bbb" ? $@"C:\songs\{id}.m4a" : null;
        player.Play([Song("aaa"), Song("bbb")]);
        Assert.False(player.IsPlayingDownload);

        player.Next();
        Assert.True(player.IsPlayingDownload);
        Assert.Equal(@"C:\songs\bbb.m4a", audio.Loaded);
        audio.Raise(new AudioFileEvent.StatusChanged(PlaybackStatus.Playing));
        Assert.Equal(PlaybackStatus.Playing, player.Status);
        // The web player's events don't count while the file plays.
        player.Handle(new PlayerMessage.StateChange(PlayerState.Paused));
        Assert.Equal(PlaybackStatus.Playing, player.Status);

        player.Previous();
        Assert.False(player.IsPlayingDownload);
        Assert.True(audio.Stopped);
    }

    [Fact]
    public void MinimizingPausesYouTubeUnlessBackgroundPlayIsOn()
    {
        var page = new FakePage();
        var backgroundPlay = false;
        var (player, _) = Ready(new PlayerController(page, isBackgroundPlayEnabled: () => backgroundPlay), page);
        player.Play([Song("aaa")]);
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        player.HandleAppBackgrounded();
        Assert.Equal(PlayerBridge.Pause, page.Scripts[^1]);
        // A play that slips through is paused again.
        page.Scripts.Clear();
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        Assert.Equal([PlayerBridge.Pause], page.Scripts);

        player.HandleAppForegrounded();
        backgroundPlay = true;
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        page.Scripts.Clear();
        player.HandleAppBackgrounded();
        Assert.Empty(page.Scripts);
    }

    internal static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++) await Task.Delay(10);
        Assert.True(condition());
    }
}
