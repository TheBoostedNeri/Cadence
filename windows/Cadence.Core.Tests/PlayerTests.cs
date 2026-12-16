using Cadence.Core.Models;
using Cadence.Core.Playback;

namespace Cadence.Core.Tests;

public class PlayerTests
{
    private sealed class FakePage : IPlayerPage
    {
        public int PageLoads { get; private set; }
        public List<string> Scripts { get; } = [];
        public void LoadPage() => PageLoads += 1;
        public void Evaluate(string script) => Scripts.Add(script);
    }

    private static Track Song(string id, double duration = 200) => new(id, $"Song {id}", "Artist", null, null, duration);

    private static (PlayerController Player, FakePage Page) ReadyPlayer(params Track[] tracks)
    {
        var page = new FakePage();
        var player = new PlayerController(page);
        player.Play(tracks, 0);
        player.Handle(new PlayerMessage.Ready());
        return (player, page);
    }

    [Fact]
    public void ParsesThePagesMessages()
    {
        Assert.Equal(new PlayerMessage.Ready(), PlayerBridge.Parse("""{"event":"ready","data":null}"""));
        Assert.Equal(new PlayerMessage.StateChange(PlayerState.Playing), PlayerBridge.Parse("""{"event":"state","data":1}"""));
        Assert.Equal(new PlayerMessage.Progress(12.5, 200), PlayerBridge.Parse("""{"event":"progress","data":{"current":12.5,"duration":200}}"""));
        Assert.Equal(new PlayerMessage.Error(150), PlayerBridge.Parse("""{"event":"error","data":150}"""));
        Assert.Null(PlayerBridge.Parse("""{"event":"state","data":42}"""));
        Assert.Null(PlayerBridge.Parse("not json"));
    }

    [Fact]
    public void OnlyRealVideoIdsGoIntoScripts()
    {
        Assert.True(PlayerBridge.IsValidVideoId("dQw4w9WgXcQ"));
        Assert.False(PlayerBridge.IsValidVideoId("x'); alert(1); ('"));
        Assert.Throws<ArgumentException>(() => PlayerBridge.Load("a b", autoplay: true));
        Assert.Equal("player.loadVideoById({ videoId: 'abc_-1', startSeconds: 1.5 });", PlayerBridge.Load("abc_-1", autoplay: true, 1.5));
    }

    [Fact]
    public void TheFirstSongWaitsForThePage()
    {
        var page = new FakePage();
        var player = new PlayerController(page);
        player.Play([Song("aaa"), Song("bbb")], 0);
        Assert.Equal(1, page.PageLoads);
        Assert.Empty(page.Scripts);
        Assert.Equal(PlaybackStatus.Loading, player.Status);

        player.Handle(new PlayerMessage.Ready());
        Assert.Contains(page.Scripts, script => script.Contains("loadVideoById({ videoId: 'aaa'"));
    }

    [Fact]
    public void NextAndPreviousMoveThroughTheQueue()
    {
        var (player, page) = ReadyPlayer(Song("aaa"), Song("bbb"));
        player.Next();
        Assert.Equal("bbb", player.CurrentTrack?.Id);
        Assert.False(player.HasNext);
        player.Next();
        Assert.Equal("bbb", player.CurrentTrack?.Id);

        // Early in a song, Previous goes back; later it restarts the song.
        player.Previous();
        Assert.Equal("aaa", player.CurrentTrack?.Id);
        player.Handle(new PlayerMessage.Progress(30, 200));
        player.Previous();
        Assert.Equal("aaa", player.CurrentTrack?.Id);
        Assert.Equal("player.seekTo(0, true);", page.Scripts[^1]);
    }

    [Fact]
    public void ASeekIgnoresTheOldPositionUntilItLands()
    {
        var (player, page) = ReadyPlayer(Song("aaa"));
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        player.Handle(new PlayerMessage.Progress(10, 200));
        player.Seek(120);
        Assert.Equal("player.seekTo(120, true);", page.Scripts[^1]);

        player.Handle(new PlayerMessage.Progress(10.25, 200));
        Assert.Equal(120, player.CurrentTime);
        player.Handle(new PlayerMessage.Progress(120.5, 200));
        Assert.Equal(120.5, player.CurrentTime);
        player.Handle(new PlayerMessage.Progress(121, 200));
        Assert.Equal(121, player.CurrentTime);
    }

    [Fact]
    public void SeekingPastTheEndStopsAtTheEnd()
    {
        var (player, page) = ReadyPlayer(Song("aaa", duration: 100));
        player.Seek(500);
        Assert.Equal("player.seekTo(100, true);", page.Scripts[^1]);
    }

    [Fact]
    public void AnEndedSongPlaysTheNextAndTheLastOneStops()
    {
        var (player, _) = ReadyPlayer(Song("aaa"), Song("bbb"));
        var started = new List<string>();
        player.TrackStarted += track => started.Add(track.Id);
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        player.Handle(new PlayerMessage.StateChange(PlayerState.Ended));
        Assert.Equal("bbb", player.CurrentTrack?.Id);
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        player.Handle(new PlayerMessage.StateChange(PlayerState.Ended));
        Assert.Equal(PlaybackStatus.Ended, player.Status);
        Assert.Equal(["aaa", "bbb"], started);

        // Play again replays the last song.
        player.Resume();
        Assert.Equal(PlaybackStatus.Loading, player.Status);
    }

    [Fact]
    public void YouTubeErrorsBecomePlaybackFailures()
    {
        var (player, _) = ReadyPlayer(Song("aaa"));
        player.Handle(new PlayerMessage.Error(150));
        Assert.Equal(PlaybackStatus.Failed, player.Status);
        Assert.Equal(PlaybackFailure.EmbeddingDisabled, player.Error?.Failure);
        Assert.Equal("Can't Play Here", player.Error?.Title);
    }

    [Fact]
    public void PlayAndPauseFollowTheStatus()
    {
        var (player, page) = ReadyPlayer(Song("aaa"));
        player.Handle(new PlayerMessage.StateChange(PlayerState.Playing));
        player.TogglePlayPause();
        Assert.Equal(PlayerBridge.Pause, page.Scripts[^1]);
        player.Handle(new PlayerMessage.StateChange(PlayerState.Paused));
        player.TogglePlayPause();
        Assert.Equal(PlayerBridge.Play, page.Scripts[^1]);
    }
}
