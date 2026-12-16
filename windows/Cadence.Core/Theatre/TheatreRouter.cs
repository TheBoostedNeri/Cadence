using Cadence.Core.Catalog;
using Cadence.Core.Models;

namespace Cadence.Core.Theatre;

/// <summary>Theatre Mode's sections, in the top bar's order: the Kotlin and macOS apps' TheatreScreen.</summary>
public enum TheatreScreen
{
    Home,
    Discover,
    Playlists,
    Recents,
    Search,
    Stage,
}

public static class TheatreScreens
{
    public static string Title(this TheatreScreen screen) => screen switch
    {
        TheatreScreen.Home => "Home",
        TheatreScreen.Discover => "Discover",
        TheatreScreen.Playlists => "Playlists",
        TheatreScreen.Recents => "Recently Played",
        TheatreScreen.Search => "Search",
        _ => "Now Playing",
    };

    /// <summary>The section that matches a tab of the standard window, by its tag.</summary>
    public static TheatreScreen FromTab(string? tag) => tag switch
    {
        "discover" => TheatreScreen.Discover,
        "playlists" => TheatreScreen.Playlists,
        "recents" => TheatreScreen.Recents,
        "search" => TheatreScreen.Search,
        _ => TheatreScreen.Home,
    };
}

/// <summary>A page opened on top of a section.</summary>
public abstract record TheatrePage
{
    public sealed record AlbumOf(Track Track) : TheatrePage;
    public sealed record CatalogAlbum(string Id, Track OpenedFrom) : TheatrePage;
    public sealed record ArtistOf(Track Track) : TheatrePage;
    public sealed record ArtistSongs(Artist Artist, Track OpenedFrom) : TheatrePage;
    public sealed record PlaylistDetail(Playlist Playlist) : TheatrePage;
    public sealed record Genre(MusicGenre MusicGenre) : TheatrePage;
    public sealed record TrendingChart : TheatrePage;
    public sealed record LikedMusic : TheatrePage;
    public sealed record RecentlyAdded(IReadOnlyList<AddedTrack> Entries) : TheatrePage;
    public sealed record Downloads : TheatrePage;
    public sealed record Settings : TheatrePage;
}

/// <summary>What's on screen: a section, or the page on top of it. Focus is remembered per key.</summary>
public abstract record TheatrePageKey
{
    public sealed record Section(TheatreScreen Screen) : TheatrePageKey;
    public sealed record Page(TheatrePage Value) : TheatrePageKey;
}

/// <summary>
/// Where Theatre Mode is: its section and the pages opened on it. Now Playing (the stage) sits on
/// top of the section it was opened from, and going back returns there with its pages kept.
/// Never saved between launches.
/// </summary>
public sealed class TheatreRouter
{
    private readonly List<TheatrePage> _path = [];
    private TheatreScreen _screen = TheatreScreen.Home;

    public event Action? Changed;

    public bool IsActive { get; private set; }

    public IReadOnlyList<TheatrePage> Path => _path;

    /// <summary>The section the stage goes back to.</summary>
    public TheatreScreen StageReturn { get; private set; } = TheatreScreen.Home;

    public TheatreScreen Screen
    {
        get => _screen;
        set
        {
            var old = _screen;
            if (value == old) return;
            _screen = value;
            if (value == TheatreScreen.Stage) StageReturn = old;
            else if (!(old == TheatreScreen.Stage && value == StageReturn)) _path.Clear();
            Changed?.Invoke();
        }
    }

    public bool IsSettingsShowing => Screen != TheatreScreen.Stage && _path.LastOrDefault() is TheatrePage.Settings;

    /// <summary>Home with nothing opened on it: Back leaves Theatre Mode from here.</summary>
    public bool IsAtStart => Screen == TheatreScreen.Home && _path.Count == 0;

    public TheatrePageKey ActiveKey => Screen == TheatreScreen.Stage
        ? new TheatrePageKey.Section(TheatreScreen.Stage)
        : _path.LastOrDefault() is { } page ? new TheatrePageKey.Page(page) : new TheatrePageKey.Section(Screen);

    public void Toggle(TheatreScreen from)
    {
        if (IsActive) Exit(); else Enter(from);
    }

    public void Enter(TheatreScreen from)
    {
        _screen = from == TheatreScreen.Stage ? TheatreScreen.Home : from;
        _path.Clear();
        StageReturn = TheatreScreen.Home;
        IsActive = true;
        Changed?.Invoke();
    }

    public void Exit()
    {
        if (!IsActive) return;
        IsActive = false;
        _path.Clear();
        Changed?.Invoke();
    }

    /// <summary>Picks a section from the top bar; picking the one on screen goes back to its start.</summary>
    public void Select(TheatreScreen screen)
    {
        if (screen == _screen && screen != TheatreScreen.Stage)
        {
            if (_path.Count == 0) return;
            _path.Clear();
            Changed?.Invoke();
        }
        else
        {
            Screen = screen;
        }
    }

    public void Show(TheatrePage page)
    {
        if (_screen == TheatreScreen.Stage) _screen = StageReturn;
        _path.Add(page);
        Changed?.Invoke();
    }

    public void ShowSettings()
    {
        if (_screen == TheatreScreen.Stage) _screen = StageReturn;
        if (_path.LastOrDefault() is not TheatrePage.Settings) _path.Add(new TheatrePage.Settings());
        Changed?.Invoke();
    }

    public void GoBack()
    {
        if (_screen == TheatreScreen.Stage) _screen = StageReturn;
        else if (_path.Count > 0) _path.RemoveAt(_path.Count - 1);
        else if (_screen != TheatreScreen.Home) _screen = TheatreScreen.Home;
        else
        {
            Exit();
            return;
        }
        Changed?.Invoke();
    }

    /// <summary>Whether moving between two keys reads as going forward, for the page turn's direction.</summary>
    public static bool IsForward(TheatrePageKey from, TheatrePageKey to, int previousDepth, int newDepth) =>
        from is TheatrePageKey.Section a && to is TheatrePageKey.Section b ? b.Screen > a.Screen : newDepth >= previousDepth;
}
