using System.ComponentModel;
using Cadence.Core.Catalog;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Cadence.Core.Text;
using Cadence.Core.Theatre;
using Cadence.Core.Updates;
using Cadence.Helpers;
using Cadence.Pages;
using Cadence.Services;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Cadence.Theatre;

/// <summary>
/// Renders the active browse section or detail page in Theatre Mode, keeping loaded feeds cached
/// across tab switches and refreshing when library, recents, or playback state changes.
/// </summary>
public sealed class TheatreBrowseHost : Grid
{
    private TheatreSession? _session;
    private int _accountGeneration;
    private TheatrePageKey? _lastActiveKey;
    private int _lastPathDepth;
    private bool _animateTurn;
    private bool _animateCascade;
    private bool _isForward = true;
    private int _arrivalDelayMs;
    private int _turnSerial;
    private FrameworkElement? _currentPage;
    private readonly Dictionary<TheatrePageKey, double> _scrollOffsets = [];

    // Home feed state
    private bool _homeLoaded;
    private string? _firstName;
    private LoadState<IReadOnlyList<Track>> _liked = new LoadState<IReadOnlyList<Track>>.Idle();
    private LoadState<IReadOnlyList<Track>> _subscriptions = new LoadState<IReadOnlyList<Track>>.Idle();
    private LoadState<IReadOnlyList<AddedTrack>> _recentlyAdded = new LoadState<IReadOnlyList<AddedTrack>>.Idle();

    // Detail page states keyed by page key
    private string? _detailKey;
    private LoadState<Album> _albumState = new LoadState<Album>.Idle();
    private LoadState<Artist> _artistState = new LoadState<Artist>.Idle();
    private LoadState<IReadOnlyList<PlaylistEntry>> _playlistState = new LoadState<IReadOnlyList<PlaylistEntry>>.Idle();
    private LoadState<IReadOnlyList<Track>> _genreState = new LoadState<IReadOnlyList<Track>>.Idle();
    private LoadState<IReadOnlyList<Track>> _likedPageState = new LoadState<IReadOnlyList<Track>>.Idle();

    // Search state (persistent TextBox so typing never loses focus)
    private string _searchQuery = "";
    private string _lastSearched = "";
    private CancellationTokenSource? _searchCts;
    private LoadState<IReadOnlyList<Track>> _searchResults = new LoadState<IReadOnlyList<Track>>.Idle();
    private TextBox? _searchBox;
    private Border? _searchBoxBorder;
    private Panel? _searchResultsContainer;

    public event Action? ExitAndShowOnboardingRequested;

    public TheatreBrowseHost()
    {
        Loaded += (_, _) => Subscribe();
        Unloaded += (_, _) => Unsubscribe();
        SizeChanged += (_, _) => { if (IsLoaded && _session?.Router.Screen != TheatreScreen.Stage) Render(); };
    }

    internal void Bind(TheatreSession session)
    {
        if (_session is not null)
        {
            _session.Router.Changed -= OnRouterChanged;
            _session.SearchFocusRequested -= FocusSearchBox;
        }
        _session = session;
        session.Router.Changed += OnRouterChanged;
        session.SearchFocusRequested += FocusSearchBox;
        Render();
    }

    private void Subscribe()
    {
        AppServices.Player.PropertyChanged += OnPlayerChanged;
        AppServices.Library.PropertyChanged += OnStoreChanged;
        AppServices.Recents.PropertyChanged += OnStoreChanged;
        AppServices.Settings.PropertyChanged += OnStoreChanged;
        AppServices.Updates.PropertyChanged += OnStoreChanged;
        AppServices.Downloads.PropertyChanged += OnStoreChanged;
        AppServices.Account.SignedInChanged += OnAccountChanged;
        DiscoverModel.Changed += OnDiscoverChanged;
    }

    private void Unsubscribe()
    {
        AppServices.Player.PropertyChanged -= OnPlayerChanged;
        AppServices.Library.PropertyChanged -= OnStoreChanged;
        AppServices.Recents.PropertyChanged -= OnStoreChanged;
        AppServices.Settings.PropertyChanged -= OnStoreChanged;
        AppServices.Updates.PropertyChanged -= OnStoreChanged;
        AppServices.Downloads.PropertyChanged -= OnStoreChanged;
        AppServices.Account.SignedInChanged -= OnAccountChanged;
        DiscoverModel.Changed -= OnDiscoverChanged;
    }

    public async void AnimateLeaveToStage()
    {
        var serial = ++_turnSerial;
        var outgoing = _currentPage;
        if (outgoing is not null)
        {
            outgoing.IsHitTestVisible = false;
            TheatreFeatherScope.For(outgoing)?.AnimateOut(this, isForward: true);
        }
        TheatreAnimations.AnimateOpacity(this, 0f, TheatreTokens.FeatherFadeOutDurationMs, delayMs: TheatreTokens.FeatherFadeOutDelayMs, fromOpacity: 1f);
        await Task.Delay(TheatreTokens.FeatherOutTotalMs);
        if (_turnSerial == serial && Children.Count > 0)
        {
            Children.Clear();
            _currentPage = null;
        }
    }

    private void OnRouterChanged()
    {
        _detailKey = null;
        if (_session is { } session)
        {
            var nextKey = session.Router.ActiveKey;
            if (!session.Router.IsActive)
            {
                _lastActiveKey = null;
                _animateTurn = false;
                _animateCascade = false;
                return;
            }

            if (_lastActiveKey is null)
            {
                // Entering Theatre Mode: one build, with the arrival cascade, from the top.
                _scrollOffsets.Clear();
                _animateTurn = false;
                _animateCascade = session.Router.Screen != TheatreScreen.Stage;
                _arrivalDelayMs = 0;
            }
            else if (!Equals(_lastActiveKey, nextKey))
            {
                var fromStage = _lastActiveKey is TheatrePageKey.Section { Screen: TheatreScreen.Stage };
                _animateTurn = session.Router.Screen != TheatreScreen.Stage;
                _arrivalDelayMs = fromStage ? 0 : TheatreTokens.FeatherOutTotalMs;
                _animateCascade = false;
                _isForward = TheatreRouter.IsForward(_lastActiveKey, nextKey, _lastPathDepth, session.Router.Path.Count);
            }
            else
            {
                _animateTurn = false;
                _animateCascade = false;
                _arrivalDelayMs = 0;
            }
            _lastActiveKey = nextKey;
            _lastPathDepth = session.Router.Path.Count;
        }
        Render();
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerController.CurrentTrack)) RequestRender();
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e) => RequestRender();
    private void OnDiscoverChanged() => RequestRender();

    private void OnAccountChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        _accountGeneration++;
        _homeLoaded = false;
        _firstName = null;
        _liked = new LoadState<IReadOnlyList<Track>>.Idle();
        _subscriptions = new LoadState<IReadOnlyList<Track>>.Idle();
        _recentlyAdded = new LoadState<IReadOnlyList<AddedTrack>>.Idle();
        _likedPageState = new LoadState<IReadOnlyList<Track>>.Idle();
        RequestRender();
    });

    /// <summary>How long new data waits after a burst of changes, so the burst rebuilds once.</summary>
    private const int RenderCoalesceMs = 50;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _renderTimer;
    private bool _isRenderPending;
    /// <summary>Until when the page is still arriving: rebuilding before then would cut its motion off.</summary>
    private long _arrivingUntilMs;

    /// <summary>
    /// Rebuilds the page for new data. Stores report in bursts, on entry above all, and every
    /// rebuild replaces the page: so a burst rebuilds once, and only after the page has finished
    /// arriving. Navigation still rebuilds at once, through <see cref="Render"/>.
    /// </summary>
    private void RequestRender()
    {
        if (_isRenderPending) return;
        _isRenderPending = true;
        if (_renderTimer is null)
        {
            _renderTimer = DispatcherQueue.CreateTimer();
            _renderTimer.IsRepeating = false;
            _renderTimer.Tick += (_, _) =>
            {
                var wait = _arrivingUntilMs - Environment.TickCount64;
                if (wait > 0)
                {
                    _renderTimer.Interval = TimeSpan.FromMilliseconds(wait);
                    _renderTimer.Start();
                    return;
                }
                if (_isRenderPending) Render();
            };
        }
        _renderTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(RenderCoalesceMs, _arrivingUntilMs - Environment.TickCount64));
        _renderTimer.Start();
    }

    private TheatreTurnContext BuildTurnContext(TheatrePageKey pageKey) =>
        new(
            _animateTurn,
            _animateCascade,
            _isForward,
            _arrivalDelayMs,
            _scrollOffsets.TryGetValue(pageKey, out var offset) ? offset : 0.0,
            newOffset => _scrollOffsets[pageKey] = newOffset);

    public async void Render()
    {
        if (_session is not { } session || !session.Router.IsActive || session.Router.Screen == TheatreScreen.Stage) return;
        // Not laid out yet, as when Theatre Mode is just being shown: SizeChanged builds the page
        // once at its real size, with the turn or cascade still to play.
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        // This build has everything a waiting data rebuild would.
        _isRenderPending = false;
        _renderTimer?.Stop();
        if (_animateCascade || _animateTurn)
        {
            _arrivingUntilMs = Environment.TickCount64 + (_animateTurn ? _arrivalDelayMs + TheatreTokens.ArrivalSettleMs : TheatreTokens.ArrivalSettleMs);
        }

        var width = ActualWidth;
        var height = ActualHeight;

        var isTurn = _animateTurn;
        var delayMs = _arrivalDelayMs;
        var forward = _isForward;
        var outgoing = isTurn ? _currentPage : null;
        var serial = ++_turnSerial;

        var content = session.Router.ActiveKey switch
        {
            TheatrePageKey.Section section => section.Screen switch
            {
                TheatreScreen.Home => BuildHome(session, width, height),
                TheatreScreen.Discover => BuildDiscover(session, width, height),
                TheatreScreen.Playlists => BuildPlaylists(session, width, height),
                TheatreScreen.Recents => BuildRecents(session, width, height),
                TheatreScreen.Search => BuildSearch(session, width, height),
                _ => new Grid(),
            },
            TheatrePageKey.Page page => page.Value switch
            {
                TheatrePage.AlbumOf albumOf => BuildAlbum(session, track: albumOf.Track, albumId: null, openedFrom: null, width, height),
                TheatrePage.CatalogAlbum catAlbum => BuildAlbum(session, track: null, albumId: catAlbum.Id, openedFrom: catAlbum.OpenedFrom, width, height),
                TheatrePage.ArtistOf artistOf => BuildArtist(session, artistOf.Track, width, height),
                TheatrePage.ArtistSongs artistSongs => BuildArtistSongs(session, artistSongs.Artist, artistSongs.OpenedFrom, width, height),
                TheatrePage.PlaylistDetail detail => BuildPlaylistDetail(session, detail.Playlist, width, height),
                TheatrePage.Genre genre => BuildGenre(session, genre.MusicGenre, width, height),
                TheatrePage.TrendingChart => BuildTrendingChart(session, width, height),
                TheatrePage.LikedMusic => BuildLikedMusic(session, width, height),
                TheatrePage.RecentlyAdded added => BuildRecentlyAdded(session, added.Entries, width, height),
                TheatrePage.Downloads => BuildDownloads(session, width, height),
                TheatrePage.Settings => BuildSettings(session, width, height),
                _ => new Grid(),
            },
            _ => new Grid(),
        };

        _animateTurn = false;
        _animateCascade = false;
        _arrivalDelayMs = 0;

        if (isTurn && outgoing is not null)
        {
            foreach (var stale in Children.ToList())
            {
                if (!ReferenceEquals(stale, outgoing)) Children.Remove(stale);
            }
            outgoing.IsHitTestVisible = false;
            TheatreFeatherScope.For(outgoing)?.AnimateOut(this, forward);
            var outgoingVisual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(outgoing);
            outgoingVisual.Opacity = 1f;
            TheatreAnimations.AnimateOpacity(outgoing, 0f, TheatreTokens.FeatherFadeOutDurationMs, delayMs: TheatreTokens.FeatherFadeOutDelayMs, fromOpacity: 1f);

            var contentVisual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(content);
            contentVisual.Opacity = delayMs > 0 ? 0f : 1f;
            Children.Add(content);
            _currentPage = content as FrameworkElement;
            if (delayMs > 0)
            {
                TheatreAnimations.AnimateOpacity(content, 1f, TheatreTokens.FeatherOutTotalMs / 2, delayMs: delayMs, fromOpacity: 0f);
            }

            await Task.Delay(TheatreTokens.FeatherOutTotalMs);
            if (_turnSerial == serial) Children.Remove(outgoing);
        }
        else
        {
            Children.Clear();
            Children.Add(content);
            _currentPage = content as FrameworkElement;
        }
    }

    // -----------------------------------------------------------------------
    // Home
    // -----------------------------------------------------------------------

    private UIElement BuildHome(TheatreSession session, double width, double height)
    {
        EnsureHomeLoaded();
        _ = DiscoverModel.LoadTrendingAsync();
        if (AppServices.Account.IsSignedIn && AppServices.Library.Playlists is LoadState<IReadOnlyList<Playlist>>.Idle)
        {
            _ = AppServices.Library.LoadPlaylistsAsync();
        }

        var player = AppServices.Player;
        var isSignedIn = AppServices.Account.IsSignedIn;
        var recentTracks = AppServices.Recents.Plays.Select(p => p.Track).ToList();
        var likedTracks = (_liked as LoadState<IReadOnlyList<Track>>.Loaded)?.Value ?? [];
        var trendingTracks = (DiscoverModel.Trending as LoadState<IReadOnlyList<Track>>.Loaded)?.Value ?? [];

        var (eyebrow, heroTrack, heroTracks) =
            recentTracks.Count > 0 ? ("Pick Up Where You Left Off", (Track?)recentTracks[0], (IReadOnlyList<Track>)recentTracks)
            : likedTracks.Count > 0 ? ("From Your Liked Music", likedTracks[0], likedTracks)
            : trendingTracks.Count > 0 ? ("Trending Now", trendingTracks[0], trendingTracks)
            : (_firstName is not null && isSignedIn ? $"Welcome, {_firstName}" : "Cadence", null, []);

        var heroButtons = new List<TheatreButtonSpec>();
        if (heroTracks.Count > 0)
        {
            heroButtons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("home-play"), "Play", kind =>
            {
                if (kind == TheatreActionKind.Alternate && !player.isShuffledSafe()) player.ToggleShuffle();
                player.Play(heroTracks);
            }, "\uE768", IsProminent: true));
        }
        if (!isSignedIn && AppServices.Account.IsConfigured)
        {
            heroButtons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("home-connect"), "Connect Account", kind => { _ = SignInFromTheatreAsync(session); }, "\uE77B"));
        }

        var shelves = new List<TheatreShelfSpec>();
        if (recentTracks.Count > 0)
        {
            shelves.Add(new TheatreShelfSpec(
                "recents",
                "Continue Listening",
                recentTracks.Take(TheatreTokens.ShelfLimit).Select((t, i) => TrackTile(session, "recents", i, t, recentTracks)).ToList()));
        }
        if (isSignedIn)
        {
            var playlistsState = AppServices.Library.Playlists;
            var playlists = playlistsState.ValueOrDefault ?? [];
            if (playlistsState is LoadState<IReadOnlyList<Playlist>>.Loading || playlists.Count > 0 || playlistsState is LoadState<IReadOnlyList<Playlist>>.Failed)
            {
                shelves.Add(new TheatreShelfSpec(
                    "playlists",
                    "Your Playlists",
                    playlists.Take(TheatreTokens.ShelfLimit).Select((p, i) => PlaylistTile(session, "playlists", i, p)).ToList(),
                    IsLoading: playlistsState is LoadState<IReadOnlyList<Playlist>>.Loading,
                    Error: (playlistsState as LoadState<IReadOnlyList<Playlist>>.Failed)?.Error,
                    OnRetry: () => _ = AppServices.Library.LoadPlaylistsAsync(),
                    SeeAll: playlists.Count > TheatreTokens.ShelfLimit ? () => session.Router.Screen = TheatreScreen.Playlists : null,
                    SeeAllSubtitle: $"{playlists.Count} playlists"));
            }
            if (_liked is LoadState<IReadOnlyList<Track>>.Loading || likedTracks.Count > 0 || _liked is LoadState<IReadOnlyList<Track>>.Failed)
            {
                shelves.Add(new TheatreShelfSpec(
                    "liked",
                    "Liked Music",
                    likedTracks.Take(TheatreTokens.ShelfLimit).Select((t, i) => TrackTile(session, "liked", i, t, likedTracks)).ToList(),
                    IsLoading: _liked is LoadState<IReadOnlyList<Track>>.Loading,
                    Error: (_liked as LoadState<IReadOnlyList<Track>>.Failed)?.Error,
                    OnRetry: () => { _homeLoaded = false; EnsureHomeLoaded(force: true); },
                    SeeAll: likedTracks.Count > TheatreTokens.ShelfLimit ? () => session.Router.Show(new TheatrePage.LikedMusic()) : null,
                    SeeAllSubtitle: Songs.Count(likedTracks.Count)));
            }
            var onRepeat = AppServices.Recents.Plays
                .Where(p => p.PlayCount >= 2)
                .OrderByDescending(p => p.PlayCount)
                .Take(TheatreTokens.ShelfLimit)
                .Select(p => p.Track)
                .ToList();
            if (onRepeat.Count > 0)
            {
                shelves.Add(new TheatreShelfSpec(
                    "repeat",
                    "On Repeat",
                    onRepeat.Select((t, i) => TrackTile(session, "repeat", i, t, onRepeat)).ToList()));
            }
            var added = _recentlyAdded.ValueOrDefault ?? [];
            if (_recentlyAdded is LoadState<IReadOnlyList<AddedTrack>>.Loading || added.Count > 0)
            {
                var addedTracks = added.Select(a => a.Track).ToList();
                shelves.Add(new TheatreShelfSpec(
                    "added",
                    "Recently Added",
                    addedTracks.Take(TheatreTokens.ShelfLimit).Select((t, i) => TrackTile(session, "added", i, t, addedTracks)).ToList(),
                    IsLoading: _recentlyAdded is LoadState<IReadOnlyList<AddedTrack>>.Loading,
                    SeeAll: added.Count > TheatreTokens.ShelfLimit ? () => session.Router.Show(new TheatrePage.RecentlyAdded(added)) : null,
                    SeeAllSubtitle: Songs.Count(added.Count)));
            }
            var subs = _subscriptions.ValueOrDefault ?? [];
            if (_subscriptions is LoadState<IReadOnlyList<Track>>.Loading || subs.Count > 0)
            {
                shelves.Add(new TheatreShelfSpec(
                    "subs",
                    "New From Your Subscriptions",
                    subs.Take(TheatreTokens.ShelfLimit).Select((t, i) => TrackTile(session, "subs", i, t, subs)).ToList(),
                    IsLoading: _subscriptions is LoadState<IReadOnlyList<Track>>.Loading));
            }
        }

        shelves.Add(new TheatreShelfSpec(
            "trending",
            "Trending Now",
            trendingTracks.Take(TheatreTokens.ShelfLimit).Select((t, i) => TrackTile(session, "trending", i, t, trendingTracks)).ToList(),
            IsLoading: DiscoverModel.Trending is LoadState<IReadOnlyList<Track>>.Loading,
            Error: (DiscoverModel.Trending as LoadState<IReadOnlyList<Track>>.Failed)?.Error,
            OnRetry: () => _ = DiscoverModel.LoadTrendingAsync(force: true),
            SeeAll: trendingTracks.Count > TheatreTokens.ShelfLimit ? () => session.Router.Show(new TheatrePage.TrendingChart()) : null,
            SeeAllSubtitle: Songs.Count(trendingTracks.Count)));

        var hero = new TheatreHeroContent(
            eyebrow,
            heroTrack?.Title ?? "Cadence",
            heroTrack?.Artist ?? (isSignedIn ? "" : "Connect YouTube to see your playlists and likes."),
            heroButtons,
            heroTrack?.LargeArtworkUrl ?? heroTrack?.ArtworkUrl);

        var homeKey = new TheatrePageKey.Section(TheatreScreen.Home);
        return TheatreComponents.BuildShelvesPage(session, homeKey, hero, shelves, width, height, turn: BuildTurnContext(homeKey));
    }

    private void EnsureHomeLoaded(bool force = false)
    {
        if ((_homeLoaded && !force) || !AppServices.Account.IsSignedIn) return;
        _homeLoaded = true;
        var gen = _accountGeneration;
        _ = LoadHomeAsync(gen, force);
    }

    private async Task LoadHomeAsync(int gen, bool force)
    {
        bool IsCurrent() => gen == _accountGeneration;
        await Task.WhenAll(
            LoadHomePart(() => _liked, s => _liked = s, force, IsCurrent, () => AppServices.YouTube.LikedMusicAsync()),
            LoadHomePart(() => _subscriptions, s => _subscriptions = s, force, IsCurrent, () => AppServices.YouTube.NewFromSubscriptionsAsync()),
            LoadFirstNameAsync(gen),
            LoadRecentlyAddedAsync(gen, force));
    }

    private async Task LoadHomePart<T>(Func<LoadState<T>> get, Action<LoadState<T>> set, bool force, Func<bool> isCurrent, Func<Task<T>> load)
    {
        if (get().IsLoaded && !force) return;
        if (!get().IsLoaded) { set(new LoadState<T>.Loading()); RequestRender(); }
        try
        {
            var value = await load();
            if (!isCurrent()) return;
            set(new LoadState<T>.Loaded(value));
        }
        catch (Exception error)
        {
            if (!isCurrent()) return;
            if (!get().IsLoaded) set(new LoadState<T>.Failed(AppError.From(error)));
        }
        RequestRender();
    }

    private async Task LoadFirstNameAsync(int gen)
    {
        if (_firstName is not null) return;
        var name = await AppServices.YouTube.ProfileFirstNameAsync();
        if (gen != _accountGeneration) return;
        _firstName = name;
        RequestRender();
    }

    private async Task LoadRecentlyAddedAsync(int gen, bool force)
    {
        if (force || !AppServices.Library.Playlists.IsLoaded) await AppServices.Library.LoadPlaylistsAsync();
        if (gen != _accountGeneration) return;
        var playlists = AppServices.Library.Playlists.ValueOrDefault ?? [];
        if (playlists.Count == 0)
        {
            _recentlyAdded = new LoadState<IReadOnlyList<AddedTrack>>.Loaded([]);
            RequestRender();
            return;
        }
        await LoadHomePart(() => _recentlyAdded, s => _recentlyAdded = s, force, () => gen == _accountGeneration, () => AppServices.YouTube.RecentlyAddedAsync(playlists));
    }

    // -----------------------------------------------------------------------
    // Discover
    // -----------------------------------------------------------------------

    private UIElement BuildDiscover(TheatreSession session, double width, double height)
    {
        _ = DiscoverModel.LoadTrendingAsync();
        var trending = DiscoverModel.Trending.ValueOrDefault ?? [];
        var buttons = new List<TheatreButtonSpec>();
        if (trending.Count > 0)
        {
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("discover-chart"), "Top Songs", _ => session.Router.Show(new TheatrePage.TrendingChart()), "\uE9D2", IsProminent: true));
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("discover-shuffle"), "Shuffle the Chart", _ => PlayShuffled(trending), "\uE8B1"));
        }

        var shelves = new List<TheatreShelfSpec>
        {
            new(
                "discover-trending",
                "Trending Now",
                trending.Take(TheatreTokens.ShelfLimit).Select((t, i) => TrackTile(session, "discover-trending", i, t, trending, badge: $"{i + 1}")).ToList(),
                IsLoading: DiscoverModel.Trending is LoadState<IReadOnlyList<Track>>.Loading,
                Error: (DiscoverModel.Trending as LoadState<IReadOnlyList<Track>>.Failed)?.Error,
                OnRetry: () => _ = DiscoverModel.LoadTrendingAsync(force: true),
                SeeAll: trending.Count > TheatreTokens.ShelfLimit ? () => session.Router.Show(new TheatrePage.TrendingChart()) : null,
                SeeAllSubtitle: Songs.Count(trending.Count)),
            new(
                "discover-genres",
                "Browse by Genre",
                MusicGenre.All.Select((g, i) => new TheatreTileSpec(
                    new TheatreFocusId.Item("genres", i),
                    g.Name,
                    _ => session.Router.Show(new TheatrePage.Genre(g)),
                    Subtitle: "Top Songs",
                    SymbolGlyph: g.Glyph,
                    HasMenu: false)).ToList()),
        };

        var hero = new TheatreHeroContent(
            "Browse",
            "Discover",
            AppServices.YouTube.ChartDescription,
            buttons,
            trending.FirstOrDefault()?.LargeArtworkUrl ?? trending.FirstOrDefault()?.ArtworkUrl);

        var discoverKey = new TheatrePageKey.Section(TheatreScreen.Discover);
        return TheatreComponents.BuildShelvesPage(session, discoverKey, hero, shelves, width, height, turn: BuildTurnContext(discoverKey));
    }

    // -----------------------------------------------------------------------
    // Playlists
    // -----------------------------------------------------------------------

    private UIElement BuildPlaylists(TheatreSession session, double width, double height)
    {
        if (AppServices.Account.IsSignedIn && AppServices.Library.Playlists is LoadState<IReadOnlyList<Playlist>>.Idle)
        {
            _ = AppServices.Library.LoadPlaylistsAsync();
        }

        var isSignedIn = AppServices.Account.IsSignedIn;
        var playlists = AppServices.Library.Playlists.ValueOrDefault ?? [];
        var buttons = new List<TheatreButtonSpec>();
        if (isSignedIn)
        {
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("playlists-new"), "New Playlist", _ => session.NewPlaylist(), "\uE710", IsProminent: true));
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("playlists-liked"), "Liked Music", _ => session.Router.Show(new TheatrePage.LikedMusic()), "\uEB52"));
        }
        else if (AppServices.Account.IsConfigured)
        {
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("playlists-connect"), "Connect YouTube", kind => { _ = SignInFromTheatreAsync(session); }, "\uE77B", IsProminent: true));
        }
        if (AppServices.Settings.IsDownloadsEnabled || AppServices.Downloads.Songs.Count > 0)
        {
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("playlists-downloads"), "Downloads", _ => session.Router.Show(new TheatrePage.Downloads()), "\uE896"));
        }

        var shelves = new List<TheatreShelfSpec>();
        if (isSignedIn)
        {
            var tiles = new List<TheatreTileSpec>
            {
                new(new TheatreFocusId.Item("playlists-grid", 0), "New Playlist", _ => session.NewPlaylist(), SymbolGlyph: "\uE710", HasMenu: false),
            };
            for (var i = 0; i < playlists.Count; i++)
            {
                tiles.Add(PlaylistTile(session, "playlists-grid", i + 1, playlists[i]));
            }
            shelves.Add(new TheatreShelfSpec(
                "playlists-grid",
                "",
                tiles,
                IsLoading: AppServices.Library.Playlists is LoadState<IReadOnlyList<Playlist>>.Loading && playlists.Count == 0,
                Error: (AppServices.Library.Playlists as LoadState<IReadOnlyList<Playlist>>.Failed)?.Error,
                OnRetry: () => _ = AppServices.Library.LoadPlaylistsAsync()));
        }

        var hero = new TheatreHeroContent(
            "Library",
            "Playlists",
            isSignedIn ? $"{playlists.Count} playlists" : "Connect your YouTube account to see your playlists.",
            buttons,
            playlists.FirstOrDefault()?.LargeArtworkUrl ?? playlists.FirstOrDefault()?.ArtworkUrl);

        var playlistsKey = new TheatrePageKey.Section(TheatreScreen.Playlists);
        return TheatreComponents.BuildShelvesPage(session, playlistsKey, hero, shelves, width, height, wrapsShelves: true, turn: BuildTurnContext(playlistsKey));
    }

    // -----------------------------------------------------------------------
    // Recents & Detail Lists
    // -----------------------------------------------------------------------

    private UIElement BuildRecents(TheatreSession session, double width, double height)
    {
        var plays = AppServices.Recents.Plays;
        var tracks = plays.Select(p => p.Track).ToList();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var buttons = tracks.Count > 0
            ? new List<TheatreButtonSpec>
            {
                new(new TheatreFocusId.Action("recents-play"), "Play", _ => AppServices.Player.Play(tracks), "\uE768", IsProminent: true),
                new(new TheatreFocusId.Action("recents-shuffle"), "Shuffle", _ => PlayShuffled(tracks), "\uE8B1"),
                new(new TheatreFocusId.Action("recents-clear"), "Clear", _ => session.Confirm(
                    "Clear Recently Played?",
                    "Your listening history on this PC will be cleared.",
                    "Clear",
                    isDestructive: true,
                    () => AppServices.Recents.Clear()), "\uE74D", IsDestructive: true),
            }
            : [new TheatreButtonSpec(new TheatreFocusId.Action("recents-home"), "Browse Home", _ => session.Router.Screen = TheatreScreen.Home, IsProminent: true)];

        var rows = plays.Select((play, idx) => new TheatreSongRowSpec(
            new TheatreFocusId.Item("recents", idx),
            play.Track.Title,
            kind =>
            {
                if (kind == TheatreActionKind.More)
                {
                    session.ShowTrackMenu(play.Track, onRemoveFromRecents: () => AppServices.Recents.Remove(play.Track));
                }
                else
                {
                    if (kind == TheatreActionKind.Alternate && !AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
                    AppServices.Player.Play(tracks, idx);
                }
            },
            play.Track.Artist,
            play.Track.ArtworkUrl,
            Detail: RelativeTimeText(play.LastPlayedAtMillis, now),
            IsCurrent: play.Track.IsSameSong(AppServices.Player.CurrentTrack))).ToList();

        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Section(TheatreScreen.Recents),
            "History",
            "Recently Played",
            plays.Count == 0 ? "No history yet" : Songs.Count(plays.Count),
            tracks.FirstOrDefault()?.LargeArtworkUrl ?? tracks.FirstOrDefault()?.ArtworkUrl,
            "\uE81C",
            buttons,
            rows,
            width,
            height,
            emptyTitle: "Nothing Played Yet",
            emptyMessage: "Songs you play will show up here.",
            turn: BuildTurnContext(new TheatrePageKey.Section(TheatreScreen.Recents)));
    }

    private UIElement BuildPlaylistDetail(TheatreSession session, Playlist playlist, double width, double height)
    {
        var current = AppServices.Library.Current(playlist);
        var key = $"playlist:{playlist.Id}";
        if (_detailKey != key)
        {
            _detailKey = key;
            _playlistState = new LoadState<IReadOnlyList<PlaylistEntry>>.Loading();
            _ = LoadDetailAsync(key, () => AppServices.Library.EntriesAsync(current), state => _playlistState = state);
        }

        var entries = _playlistState.ValueOrDefault ?? [];
        var tracks = entries.Select(e => e.Track).ToList();
        var buttons = new List<TheatreButtonSpec>();
        if (tracks.Count > 0)
        {
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("pl-play"), "Play", _ => AppServices.Player.Play(tracks), "\uE768", IsProminent: true));
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("pl-shuffle"), "Shuffle", _ => PlayShuffled(tracks), "\uE8B1"));
        }
        buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("pl-more"), "More", _ => session.ShowPlaylistMenu(current, () => session.Router.GoBack()), "\uE712"));

        var rows = entries.Select((entry, idx) => SongRow(session, $"pl-{playlist.Id}", idx, entry.Track, tracks, playlistContext: current, onRemoveFromPlaylist: () =>
        {
            _ = RemoveEntryAsync(session, entry, current);
        })).ToList();

        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Page(new TheatrePage.PlaylistDetail(playlist)),
            "Playlist",
            current.Title,
            Songs.Count(_playlistState.IsLoaded ? tracks.Count : current.ItemCount),
            current.LargeArtworkUrl ?? current.ArtworkUrl,
            "\uE90B",
            buttons,
            rows,
            width,
            height,
            isLoading: _playlistState is LoadState<IReadOnlyList<PlaylistEntry>>.Loading,
            error: (_playlistState as LoadState<IReadOnlyList<PlaylistEntry>>.Failed)?.Error,
            onRetry: () => { _detailKey = null; Render(); },
            emptyTitle: "No Songs",
            emptyMessage: "Add songs to this playlist from any song menu.",
            turn: BuildTurnContext(new TheatrePageKey.Page(new TheatrePage.PlaylistDetail(playlist))));
    }

    private async Task RemoveEntryAsync(TheatreSession session, PlaylistEntry entry, Playlist playlist)
    {
        var previous = _playlistState;
        if (previous is LoadState<IReadOnlyList<PlaylistEntry>>.Loaded loaded)
        {
            _playlistState = new LoadState<IReadOnlyList<PlaylistEntry>>.Loaded(loaded.Value.Where(e => e.Id != entry.Id).ToList());
            Render();
        }
        try
        {
            await AppServices.Library.RemoveAsync(entry, playlist);
        }
        catch (Exception error)
        {
            _playlistState = previous;
            Render();
            session.Notice(AppError.From(error));
        }
    }

    private UIElement BuildTrendingChart(TheatreSession session, double width, double height)
    {
        _ = DiscoverModel.LoadTrendingAsync();
        var tracks = DiscoverModel.Trending.ValueOrDefault ?? [];
        var rows = tracks.Select((t, i) => SongRow(session, "chart", i, t, tracks, leadingNumber: i + 1)).ToList();

        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Page(new TheatrePage.TrendingChart()),
            "Charts",
            "Trending Now",
            AppServices.YouTube.ChartDescription,
            tracks.FirstOrDefault()?.LargeArtworkUrl ?? tracks.FirstOrDefault()?.ArtworkUrl,
            "\uE9D2",
            ListButtons("chart", tracks),
            rows,
            width,
            height,
            isLoading: DiscoverModel.Trending is LoadState<IReadOnlyList<Track>>.Loading,
            error: (DiscoverModel.Trending as LoadState<IReadOnlyList<Track>>.Failed)?.Error,
            onRetry: () => _ = DiscoverModel.LoadTrendingAsync(force: true),
            turn: BuildTurnContext(new TheatrePageKey.Page(new TheatrePage.TrendingChart())));
    }

    private UIElement BuildLikedMusic(TheatreSession session, double width, double height)
    {
        var key = "liked-music";
        if (_detailKey != key)
        {
            _detailKey = key;
            if (_liked is LoadState<IReadOnlyList<Track>>.Loaded loaded)
            {
                _likedPageState = loaded;
            }
            else
            {
                _likedPageState = new LoadState<IReadOnlyList<Track>>.Loading();
                _ = LoadDetailAsync(key, () => AppServices.YouTube.LikedMusicAsync(), state => _likedPageState = state);
            }
        }
        var tracks = _likedPageState.ValueOrDefault ?? [];
        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Page(new TheatrePage.LikedMusic()),
            "Playlist",
            "Liked Music",
            Songs.Count(tracks.Count),
            tracks.FirstOrDefault()?.LargeArtworkUrl ?? tracks.FirstOrDefault()?.ArtworkUrl,
            "\uEB52",
            ListButtons("liked-page", tracks),
            tracks.Select((t, i) => SongRow(session, "liked-page", i, t, tracks)).ToList(),
            width,
            height,
            isLoading: _likedPageState is LoadState<IReadOnlyList<Track>>.Loading,
            error: (_likedPageState as LoadState<IReadOnlyList<Track>>.Failed)?.Error,
            onRetry: () => { _detailKey = null; Render(); },
            emptyTitle: "No Liked Songs Yet",
            emptyMessage: "Songs you like on YouTube show up here.",
            turn: BuildTurnContext(new TheatrePageKey.Page(new TheatrePage.LikedMusic())));
    }

    private UIElement BuildRecentlyAdded(TheatreSession session, IReadOnlyList<AddedTrack> entries, double width, double height)
    {
        var tracks = entries.Select(e => e.Track).ToList();
        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Page(new TheatrePage.RecentlyAdded(entries)),
            "Library",
            "Recently Added",
            Songs.Count(tracks.Count),
            tracks.FirstOrDefault()?.LargeArtworkUrl ?? tracks.FirstOrDefault()?.ArtworkUrl,
            "\uE90B",
            ListButtons("added", tracks),
            entries.Select((e, i) => SongRow(session, "added", i, e.Track, tracks, detailOverride: e.AddedAt)).ToList(),
            width,
            height,
            turn: BuildTurnContext(new TheatrePageKey.Page(new TheatrePage.RecentlyAdded(entries))));
    }

    private UIElement BuildGenre(TheatreSession session, MusicGenre genre, double width, double height)
    {
        var key = $"genre:{genre.Id}";
        if (_detailKey != key)
        {
            _detailKey = key;
            _genreState = new LoadState<IReadOnlyList<Track>>.Loading();
            _ = LoadDetailAsync(key, () => AppServices.Catalog.TopSongsAsync(genre), state => _genreState = state);
        }
        var tracks = _genreState.ValueOrDefault ?? [];
        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Page(new TheatrePage.Genre(genre)),
            "Genre",
            genre.Name,
            "Top Songs",
            tracks.FirstOrDefault()?.LargeArtworkUrl ?? tracks.FirstOrDefault()?.ArtworkUrl,
            genre.Glyph,
            ListButtons($"genre-{genre.Id}", tracks),
            tracks.Select((t, i) => SongRow(session, $"genre-{genre.Id}", i, t, tracks, leadingNumber: i + 1)).ToList(),
            width,
            height,
            isLoading: _genreState is LoadState<IReadOnlyList<Track>>.Loading,
            error: (_genreState as LoadState<IReadOnlyList<Track>>.Failed)?.Error,
            onRetry: () => { _detailKey = null; Render(); },
            emptyTitle: "No Songs Here Yet",
            emptyMessage: $"Apple has no {genre.Name} chart for your region.",
            turn: BuildTurnContext(new TheatrePageKey.Page(new TheatrePage.Genre(genre))));
    }

    private UIElement BuildDownloads(TheatreSession session, double width, double height)
    {
        var tracks = AppServices.Downloads.Songs.Select(s => s.Track).ToList();
        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Page(new TheatrePage.Downloads()),
            "Offline",
            "Downloads",
            Songs.Count(tracks.Count),
            tracks.FirstOrDefault()?.LargeArtworkUrl ?? tracks.FirstOrDefault()?.ArtworkUrl,
            "\uE896",
            ListButtons("downloads", tracks),
            tracks.Select((t, i) => SongRow(session, "downloads", i, t, tracks)).ToList(),
            width,
            height,
            emptyTitle: "No Downloaded Songs",
            emptyMessage: "Download songs from any song menu to play them offline.",
            turn: BuildTurnContext(new TheatrePageKey.Page(new TheatrePage.Downloads())));
    }

    private UIElement BuildAlbum(TheatreSession session, Track? track, string? albumId, Track? openedFrom, double width, double height)
    {
        var key = albumId is not null ? $"albumId:{albumId}" : $"albumTrack:{track?.Id}";
        if (_detailKey != key)
        {
            _detailKey = key;
            _albumState = new LoadState<Album>.Loading();
            _ = LoadDetailAsync(key, async () =>
            {
                var album = albumId is not null
                    ? await AppServices.Catalog.AlbumAsync(albumId)
                    : track is not null
                        ? await AppServices.Catalog.AlbumContainingAsync(track)
                        : null;
                return album ?? throw new AppError(AppErrorKind.NotFound, "Apple's catalog doesn't list an album for this song.");
            }, state => _albumState = state);
        }

        var album = _albumState.ValueOrDefault;
        var tracks = album?.Tracks ?? [];
        var refTrack = openedFrom ?? track ?? tracks.FirstOrDefault();
        var buttons = ListButtons("album", tracks);
        if (refTrack is not null && !string.IsNullOrWhiteSpace(refTrack.Artist))
        {
            buttons.Add(new TheatreButtonSpec(new TheatreFocusId.Action("album-artist"), "Go to Artist", _ => session.Router.Show(new TheatrePage.ArtistOf(refTrack)), "\uE77B"));
        }

        TheatrePage page = albumId is not null && openedFrom is not null
            ? new TheatrePage.CatalogAlbum(albumId, openedFrom)
            : new TheatrePage.AlbumOf(track!);

        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Page(page),
            "Album",
            album?.Title ?? refTrack?.AlbumTitle ?? "Album",
            string.Join(" · ", new[] { album?.Artist ?? refTrack?.Artist, album?.ReleaseYear?.ToString() }.Where(s => !string.IsNullOrWhiteSpace(s))),
            album?.LargeArtworkUrl ?? album?.ArtworkUrl ?? refTrack?.LargeArtworkUrl ?? refTrack?.ArtworkUrl,
            "\uE93C",
            buttons,
            tracks.Select((t, i) => SongRow(
                session,
                "album",
                i,
                t,
                tracks,
                leadingNumber: i + 1,
                hideArtist: album is not null && string.Equals(t.Artist, album.Artist, StringComparison.OrdinalIgnoreCase),
                hideAlbum: true)).ToList(),
            width,
            height,
            isLoading: _albumState is LoadState<Album>.Loading,
            error: (_albumState as LoadState<Album>.Failed)?.Error,
            onRetry: () => { _detailKey = null; Render(); },
            turn: BuildTurnContext(new TheatrePageKey.Page(page)));
    }

    private UIElement BuildArtist(TheatreSession session, Track track, double width, double height)
    {
        var key = $"artist:{track.Id}:{track.Artist}";
        if (_detailKey != key)
        {
            _detailKey = key;
            _artistState = new LoadState<Artist>.Loading();
            _ = LoadDetailAsync(key, async () =>
            {
                var artist = await AppServices.Catalog.ArtistOfAsync(track);
                return artist ?? throw new AppError(AppErrorKind.NotFound, "Apple's catalog doesn't list this artist.");
            }, state => _artistState = state);
        }

        var artist = _artistState.ValueOrDefault;
        var tracks = artist?.Tracks ?? [];
        var shelves = new List<TheatreShelfSpec>();
        if (_artistState is LoadState<Artist>.Loading or LoadState<Artist>.Failed || tracks.Count > 0)
        {
            shelves.Add(new TheatreShelfSpec(
                "artist-top",
                "Top Songs",
                tracks.Take(TheatreTokens.ShelfLimit).Select((t, i) => TrackTile(session, "artist-top", i, t, tracks)).ToList(),
                IsLoading: _artistState is LoadState<Artist>.Loading,
                Error: (_artistState as LoadState<Artist>.Failed)?.Error,
                OnRetry: () => { _detailKey = null; Render(); },
                SeeAll: artist is not null && tracks.Count > TheatreTokens.ShelfLimit ? () => session.Router.Show(new TheatrePage.ArtistSongs(artist, track)) : null));
        }

        if (artist is not null)
        {
            void AddReleaseShelf(string id, string title, IReadOnlyList<AlbumSummary> releases)
            {
                if (releases.Count == 0) return;
                shelves.Add(new TheatreShelfSpec(
                    id,
                    title,
                    releases.Select((r, i) => new TheatreTileSpec(
                        new TheatreFocusId.Item(id, i),
                        r.Title,
                        _ => session.Router.Show(new TheatrePage.CatalogAlbum(r.Id, track)),
                        Subtitle: r.ReleaseYear?.ToString(),
                        ArtworkUrl: r.LargeArtworkUrl ?? r.ArtworkUrl,
                        HasMenu: false)).ToList()));
            }
            AddReleaseShelf("artist-albums", "Albums", artist.Albums);
            AddReleaseShelf("artist-singles", "Singles & EPs", artist.Singles);
            AddReleaseShelf("artist-appears", "Appears On", artist.AppearsOn);
        }

        var hero = new TheatreHeroContent(
            "Artist",
            artist?.Name ?? track.Artist,
            artist?.Genre,
            ListButtons("artist", tracks),
            artist?.LatestRelease?.LargeArtworkUrl ?? artist?.LatestRelease?.ArtworkUrl ?? track.LargeArtworkUrl ?? track.ArtworkUrl);

        var artistKey = new TheatrePageKey.Page(new TheatrePage.ArtistOf(track));
        return TheatreComponents.BuildShelvesPage(session, artistKey, hero, shelves, width, height, turn: BuildTurnContext(artistKey));
    }

    private UIElement BuildArtistSongs(TheatreSession session, Artist artist, Track openedFrom, double width, double height)
    {
        return TheatreComponents.BuildListPage(
            session,
            new TheatrePageKey.Page(new TheatrePage.ArtistSongs(artist, openedFrom)),
            artist.Name,
            "Top Songs",
            Songs.Count(artist.Tracks.Count),
            artist.LatestRelease?.LargeArtworkUrl ?? artist.LatestRelease?.ArtworkUrl ?? openedFrom.ArtworkUrl,
            "\uE77B",
            ListButtons("artist-songs", artist.Tracks),
            artist.Tracks.Select((t, i) => SongRow(session, "artist-songs", i, t, artist.Tracks, detailOverride: t.AlbumAndYear)).ToList(),
            width,
            height,
            turn: BuildTurnContext(new TheatrePageKey.Page(new TheatrePage.ArtistSongs(artist, openedFrom))));
    }

    // -----------------------------------------------------------------------
    // Search (keeps persistent TextBox so typing stays focused)
    // -----------------------------------------------------------------------

    private UIElement BuildSearch(TheatreSession session, double width, double height)
    {
        EnsureSearchBox(session);
        if (_searchBoxBorder?.Parent is Panel oldParent) oldParent.Children.Remove(_searchBoxBorder);
        var turn = BuildTurnContext(new TheatrePageKey.Section(TheatreScreen.Search));
        var feather = new TheatreFeatherScope(turn.AnimateTurn, turn.IsForward, turn.ArrivalDelayMs);

        var headerW = Math.Clamp(width * TheatreTokens.ListHeaderWidthFraction, TheatreTokens.ListHeaderMinWidth, TheatreTokens.ListHeaderMaxWidth);

        var root = new Grid
        {
            Padding = new Thickness(TheatreTokens.EdgeMargin, 0, TheatreTokens.EdgeMargin, 0),
            ColumnSpacing = TheatreTokens.ListColumnSpacing - 16,
        };
        TheatreFeatherScope.Attach(root, feather);
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(headerW) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var searchHeader = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "YOUTUBE", FontSize = 13, FontWeight = FontWeights.Bold, CharacterSpacing = 120, Foreground = TheatreTokens.SecondaryTextBrush },
                new TextBlock { Text = "Search", FontSize = 38, FontWeight = FontWeights.ExtraBold, Foreground = new SolidColorBrush(Colors.White) },
                new TextBlock { Text = "Songs and music videos", FontSize = 18, Foreground = TheatreTokens.SecondaryTextBrush },
            },
        };
        feather.Register(searchHeader);
        feather.Register(_searchBoxBorder!);

        var left = new StackPanel
        {
            Padding = new Thickness(0, TheatreTokens.TopBarHeight + 16, 0, 32),
            Spacing = 14,
            Children = { searchHeader, _searchBoxBorder! },
        };
        if (turn.AnimateCascade) TheatreAnimations.AnimateCascade(left, 1);
        root.Children.Add(left);

        _searchResultsContainer = new Grid();
        Grid.SetColumn(_searchResultsContainer, 1);
        root.Children.Add(_searchResultsContainer);

        UpdateSearchResults(session);
        root.Loaded += (_, _) => root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => feather.FlushArrival(root));
        return root;
    }

    private void EnsureSearchBox(TheatreSession session)
    {
        if (_searchBox is not null && _searchBoxBorder is not null) return;

        var fieldId = new TheatreFocusId.Action("search-field");
        var box = new TextBox
        {
            PlaceholderText = "Search songs or artists",
            Text = _searchQuery,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(Colors.White),
            FontSize = 16,
        };
        box.TextChanged += (_, _) => OnSearchTextChanged(session, box.Text);
        box.PreviewKeyDown += (_, e) => OnSearchBoxKeyDown(session, box, e);

        var border = new Border
        {
            Padding = new Thickness(12, 4, 12, 4),
            CornerRadius = new CornerRadius(22),
            Background = TheatreTokens.GlassSurfaceBrush(0.16),
            BorderThickness = new Thickness(1.5),
            BorderBrush = new SolidColorBrush(TheatreTokens.White(90)),
            Child = box,
        };

        void ApplyVisual(bool focused)
        {
            border.BorderBrush = focused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(TheatreTokens.White(80));
            border.Background = focused ? TheatreTokens.GlassSurfaceBrush(0.24) : TheatreTokens.GlassSurfaceBrush(0.16);
        }
        TheatreItemWiring.Attach(border, session, fieldId, _ => box.Focus(FocusState.Programmatic), ApplyVisual);

        _searchBox = box;
        _searchBoxBorder = border;
    }

    private void FocusSearchBox() => _searchBox?.Focus(FocusState.Programmatic);

    private async void OnSearchTextChanged(TheatreSession session, string text)
    {
        _searchQuery = text;
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(SearchPolicy.TypingPause, cts.Token);
            await ExecuteSearchAsync(session, text, cts.Token);
        }
        catch (OperationCanceledException) { }
    }

    private async void OnSearchBoxKeyDown(TheatreSession session, TextBox box, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            _searchCts?.Cancel();
            var cts = _searchCts = new CancellationTokenSource();
            _lastSearched = "";
            try { await ExecuteSearchAsync(session, box.Text, cts.Token); }
            catch (OperationCanceledException) { }
            session.Focus.Move(TheatreMove.Down, TheatreScreen.Search);
        }
        else if (e.Key == VirtualKey.Down)
        {
            e.Handled = true;
            session.Focus.KeyPressed();
            session.Focus.Move(TheatreMove.Down, TheatreScreen.Search);
            FocusManager.TryMoveFocus(FocusNavigationDirection.Next);
        }
        else if (e.Key == VirtualKey.Up)
        {
            e.Handled = true;
            session.Focus.KeyPressed();
            session.Focus.Move(TheatreMove.Up, TheatreScreen.Search);
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(box.Text)) box.Text = "";
            else session.Focus.SetFocus(new TheatreFocusId.Screen(TheatreScreen.Search), byKeyboard: true);
        }
    }

    private async Task ExecuteSearchAsync(TheatreSession session, string text, CancellationToken cancellation)
    {
        var query = text.Trim();
        if (query.Length < SearchPolicy.MinimumQueryLength)
        {
            _lastSearched = "";
            _searchResults = new LoadState<IReadOnlyList<Track>>.Idle();
            UpdateSearchResults(session);
            return;
        }
        if (query == _lastSearched) return;
        _lastSearched = query;
        _searchResults = new LoadState<IReadOnlyList<Track>>.Loading();
        UpdateSearchResults(session);
        try
        {
            var results = await AppServices.YouTube.SearchAsync(query, cancellation);
            if (cancellation.IsCancellationRequested) return;
            _searchResults = new LoadState<IReadOnlyList<Track>>.Loaded(results);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            if (cancellation.IsCancellationRequested) return;
            _lastSearched = "";
            _searchResults = new LoadState<IReadOnlyList<Track>>.Failed(AppError.From(error));
        }
        UpdateSearchResults(session);
    }

    private void UpdateSearchResults(TheatreSession session)
    {
        if (_searchResultsContainer is null) return;
        _searchResultsContainer.Children.Clear();
        var fieldId = new TheatreFocusId.Action("search-field");
        var focusRows = new List<TheatreFocusRow> { new("search-box", [fieldId]) };
        var tracks = _searchResults.ValueOrDefault ?? [];

        if (_searchResults is LoadState<IReadOnlyList<Track>>.Failed failed)
        {
            var retryId = new TheatreFocusId.Action("search-retry");
            focusRows.Add(new TheatreFocusRow("search-retry", [retryId]));
            _searchResultsContainer.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = failed.Error.Title, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = failed.Error.Message, FontSize = 15, Foreground = TheatreTokens.SecondaryTextBrush, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center },
                    TheatreComponents.CreateActionButton(session, new TheatreButtonSpec(retryId, "Try Again", kind =>
                    {
                        _lastSearched = "";
                        _ = ExecuteSearchAsync(session, _searchQuery, CancellationToken.None);
                    }, "\uE72C", IsProminent: true)),
                },
            });
        }
        else if (_searchResults is LoadState<IReadOnlyList<Track>>.Loading)
        {
            _searchResultsContainer.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 12,
                Children =
                {
                    new ProgressRing { IsActive = true, Width = 36, Height = 36, Foreground = new SolidColorBrush(Colors.White) },
                    new TextBlock { Text = "Searching YouTube…", FontSize = 16, Foreground = TheatreTokens.SecondaryTextBrush },
                },
            });
        }
        else if (tracks.Count == 0)
        {
            var emptyTitle = string.IsNullOrWhiteSpace(_searchQuery) ? "Search YouTube" : "No Results";
            var emptyMessage = string.IsNullOrWhiteSpace(_searchQuery) ? "Type a song, artist, or music video." : "Try a different search.";
            _searchResultsContainer.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = emptyTitle, FontSize = 24, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = emptyMessage, FontSize = 15, Foreground = TheatreTokens.SecondaryTextBrush, HorizontalAlignment = HorizontalAlignment.Center },
                },
            });
        }
        else
        {
            var searchSheen = new TheatreLensOverlay(TheatreLensMaterial.Sheen)
            {
                FadesUnderTopBar = true,
                TopBarReferenceRoot = _searchResultsContainer,
            };
            var rowsPanel = new StackPanel { Padding = new Thickness(8, TheatreTokens.TopBarHeight + 16, 8, 64), Spacing = 4 };
            var resultsHost = new Grid { Children = { searchSheen, rowsPanel } };
            var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = resultsHost };
            var edgeFade = TheatreScrollEdgeFade.ForTopBar(scroller);
            var lookahead = new TheatreScrollLookahead(scroller, session, isHorizontal: false, TheatreTokens.TopBarHeight + 16, 36);

            for (var i = 0; i < tracks.Count; i++)
            {
                var rowSpec = SongRow(session, "search", i, tracks[i], tracks);
                focusRows.Add(new TheatreFocusRow($"search-{i}", [rowSpec.Id]));
                var row = TheatreComponents.CreateSongRow(session, rowSpec);
                edgeFade.RegisterItem(row);
                lookahead.RegisterItem(rowSpec.Id, row);
                rowsPanel.Children.Add(row);
            }

            void UpdateSearchSheen()
            {
                var id = session.Focus.Focus;
                if (session.Focus.IsFocusHidden || id is null || id.IsInTopBar || searchSheen.XamlRoot is null)
                {
                    searchSheen.SetTarget(null);
                    return;
                }
                searchSheen.SetTarget(session.ResolveLensTarget(searchSheen, id));
            }
            void OnSearchPress(int serial)
            {
                if (session.Focus.Focus is { IsInTopBar: false }) searchSheen.TriggerPress(serial);
            }

            scroller.ViewChanged += (_, _) =>
            {
                session.Focus.NoteScroll();
                UpdateSearchSheen();
            };
            resultsHost.Loaded += (_, _) =>
            {
                session.Focus.Changed += UpdateSearchSheen;
                session.PressTriggered += OnSearchPress;
                resultsHost.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateSearchSheen);
            };
            resultsHost.Unloaded += (_, _) =>
            {
                session.Focus.Changed -= UpdateSearchSheen;
                session.PressTriggered -= OnSearchPress;
            };
            _searchResultsContainer.Children.Add(scroller);
        }

        session.Focus.SetPageRows(new TheatrePageKey.Section(TheatreScreen.Search), focusRows, tracks.FirstOrDefault()?.LargeArtworkUrl ?? tracks.FirstOrDefault()?.ArtworkUrl);
    }

    // -----------------------------------------------------------------------
    // Settings
    // -----------------------------------------------------------------------

    private UIElement BuildSettings(TheatreSession session, double width, double height)
    {
        var settingsKey = new TheatrePageKey.Page(new TheatrePage.Settings());
        var turn = BuildTurnContext(settingsKey);
        var feather = new TheatreFeatherScope(turn.AnimateTurn, turn.IsForward, turn.ArrivalDelayMs);

        session.ClearPageActivators();
        var headerW = Math.Clamp(width * TheatreTokens.ListHeaderWidthFraction, TheatreTokens.ListHeaderMinWidth, TheatreTokens.ListHeaderMaxWidth);
        var artSide = Math.Min(headerW, Math.Max(180, height * 0.34));
        var isSignedIn = AppServices.Account.IsSignedIn;
        var settings = AppServices.Settings;
        var updates = AppServices.Updates;

        var accountId = new TheatreFocusId.Action("settings-account");
        var autoplayId = new TheatreFocusId.Action("settings-autoplay");
        var sweepId = new TheatreFocusId.Action("settings-sweep");
        var bgPlayId = new TheatreFocusId.Action("settings-bgplay");
        var downloadsId = new TheatreFocusId.Action("settings-downloads");
        var downloadsListId = new TheatreFocusId.Action("settings-downloads-list");
        var updateId = new TheatreFocusId.Action("settings-update");
        var termsId = new TheatreFocusId.Action("settings-terms");
        var privacyId = new TheatreFocusId.Action("settings-privacy");
        var accessId = new TheatreFocusId.Action("settings-access");
        var lrclibId = new TheatreFocusId.Action("settings-lrclib");
        var onboardingId = new TheatreFocusId.Action("settings-onboarding");

        var focusRows = new List<TheatreFocusRow>
        {
            new("s-account", [accountId]),
            new("s-autoplay", [autoplayId]),
            new("s-sweep", [sweepId]),
            new("s-bgplay", [bgPlayId]),
            new("s-downloads", [downloadsId]),
        };
        if (settings.IsDownloadsEnabled && AppServices.Downloads.Songs.Count > 0) focusRows.Add(new("s-dl-list", [downloadsListId]));
        focusRows.Add(new("s-update", [updateId]));
        focusRows.Add(new("s-terms", [termsId]));
        focusRows.Add(new("s-privacy", [privacyId]));
        focusRows.Add(new("s-access", [accessId]));
        focusRows.Add(new("s-lrclib", [lrclibId]));
        focusRows.Add(new("s-onboarding", [onboardingId]));

        var root = new Grid
        {
            Padding = new Thickness(TheatreTokens.EdgeMargin, 0, TheatreTokens.EdgeMargin, 0),
            ColumnSpacing = TheatreTokens.ListColumnSpacing - 16,
        };
        TheatreFeatherScope.Attach(root, feather);
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(headerW) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var settingsIconBox = new Border
        {
            Width = artSide,
            Height = artSide,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(TheatreTokens.StageCornerRadius),
            Background = TheatreTokens.TileFillBrush,
            Child = new FontIcon { FontSize = 64, Glyph = "\uE713", Foreground = new SolidColorBrush(Colors.White) },
        };
        var settingsTitleGroup = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = "CADENCE", FontSize = 13, FontWeight = FontWeights.Bold, CharacterSpacing = 120, Foreground = TheatreTokens.SecondaryTextBrush },
                new TextBlock { Text = "Settings", FontSize = 42, FontWeight = FontWeights.ExtraBold, Foreground = new SolidColorBrush(Colors.White) },
            },
        };
        feather.Register(settingsIconBox);
        feather.Register(settingsTitleGroup);
        var left = new StackPanel
        {
            Padding = new Thickness(0, TheatreTokens.TopBarHeight + 16, 0, 32),
            Spacing = 14,
            Children = { settingsIconBox, settingsTitleGroup },
        };
        if (turn.AnimateCascade) TheatreAnimations.AnimateCascade(left, 1);
        root.Children.Add(left);

        var rightStack = new StackPanel { Padding = new Thickness(8, TheatreTokens.TopBarHeight + 16, 8, 64), Spacing = 26 };

        rightStack.Children.Add(SettingsGroup("YouTube Account",
        [
            SettingsActionRow(session, accountId,
                isSignedIn ? "Disconnect Account" : "Connect YouTube Account",
                isSignedIn ? "Signed in to YouTube" : AppServices.Account.IsConfigured ? "Sign in in your browser for playlists and likes" : "Add DESKTOP_GOOGLE_CLIENT_ID to Config/Secrets.xcconfig",
                isDestructive: isSignedIn,
                onActivate: () =>
                {
                    if (isSignedIn)
                    {
                        session.Confirm("Disconnect Account?", "Your playlists and likes will be hidden until you sign in again.", "Disconnect", true, () =>
                        {
                            _ = AppServices.Account.SignOutAsync();
                        });
                    }
                    else if (AppServices.Account.IsConfigured)
                    {
                        _ = SignInFromTheatreAsync(session);
                    }
                }),
        ]));

        rightStack.Children.Add(SettingsGroup("Playback",
        [
            SettingsToggleRow(session, autoplayId, "Autoplay", "When the queue runs out, similar songs follow", AppServices.Player.IsAutoplayEnabled, () => AppServices.Player.ToggleAutoplay()),
        ]));

        var expRows = new List<UIElement>
        {
            SettingsToggleRow(session, sweepId, "Word-by-Word Lyrics", "Lights up synced lyrics word by word", settings.IsWordSweepEnabled, () => settings.IsWordSweepEnabled = !settings.IsWordSweepEnabled),
            SettingsToggleRow(session, bgPlayId, "YouTube Background Play", "Keep playing when the window is minimized", settings.IsBackgroundPlayEnabled, () => settings.IsBackgroundPlayEnabled = !settings.IsBackgroundPlayEnabled),
            SettingsToggleRow(session, downloadsId, "YouTube Downloads", "Save songs locally for offline playback", settings.IsDownloadsEnabled, () => settings.IsDownloadsEnabled = !settings.IsDownloadsEnabled),
        };
        if (settings.IsDownloadsEnabled && AppServices.Downloads.Songs.Count > 0)
        {
            expRows.Add(SettingsActionRow(session, downloadsListId, "Downloaded Songs", $"{Songs.Count(AppServices.Downloads.Songs.Count)} · {FileSize.Format(AppServices.Downloads.TotalBytes)}", onActivate: () => session.Router.Show(new TheatrePage.Downloads())));
        }
        rightStack.Children.Add(SettingsGroup("Experimental", expRows));

        rightStack.Children.Add(SettingsGroup("Configuration",
        [
            SettingsInfoRow("YouTube API Key", AppServices.YouTube.HasApiKey ? "Configured" : "Missing"),
            SettingsInfoRow("Google Client ID", AppServices.Account.IsConfigured ? "Configured" : "Missing"),
            SettingsInfoRow("Charts Region", AppConfig.RegionCode),
        ]));

        var updateSubtitle = updates.State switch
        {
            UpdateState.Checking => "Checking for updates…",
            UpdateState.UpToDate => "Up to date",
            UpdateState.Available avail => avail.CanInstall ? $"Version {avail.Version} ready to install" : $"Version {avail.Version} available",
            UpdateState.Downloading dl => $"Downloading {dl.Version}…",
            UpdateState.Installing ins => $"Closing to install {ins.Version}…",
            UpdateState.Failed failed => failed.Message,
            _ => "Check for updates",
        };
        rightStack.Children.Add(SettingsGroup("About",
        [
            SettingsActionRow(session, updateId, $"Cadence {AppServices.Version}", updateSubtitle, onActivate: () =>
            {
                _ = updates.State is UpdateState.Available ? updates.InstallAsync() : updates.CheckAsync();
            }),
            SettingsLinkRow(session, termsId, "YouTube Terms of Service", LegalLink.YouTubeTerms),
            SettingsLinkRow(session, privacyId, "Google Privacy Policy", LegalLink.GooglePrivacy),
            SettingsLinkRow(session, accessId, "Manage Google Account Access", LegalLink.ManageAccess),
            SettingsLinkRow(session, lrclibId, "Synced Lyrics by LRCLIB", LegalLink.Lrclib),
            SettingsActionRow(session, onboardingId, "Show Onboarding Again", "Exits Theatre Mode", onActivate: () =>
            {
                AppServices.Settings.HasCompletedOnboarding = false;
                session.Router.Exit();
                ExitAndShowOnboardingRequested?.Invoke();
            }),
        ]));

        var settingsSheen = new TheatreLensOverlay(TheatreLensMaterial.Sheen)
        {
            FadesUnderTopBar = true,
            TopBarReferenceRoot = root,
        };
        var settingsHost = new Grid { Children = { settingsSheen, rightStack } };
        var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = settingsHost };
        var edgeFade = TheatreScrollEdgeFade.ForTopBar(scroller, feather);
        for (var gi = 0; gi < rightStack.Children.Count; gi++)
        {
            if (rightStack.Children[gi] is FrameworkElement groupEl)
            {
                feather.Register(groupEl);
                if (groupEl is Panel groupPanel)
                {
                    // Fade each group title and row independently instead of vanishing an entire section at once
                    for (var ri = 0; ri < groupPanel.Children.Count; ri++)
                    {
                        if (groupPanel.Children[ri] is FrameworkElement rowEl) edgeFade.RegisterItem(rowEl);
                    }
                }
                else
                {
                    edgeFade.RegisterItem(groupEl);
                }
            }
        }
        void UpdateSettingsSheen()
        {
            var id = session.Focus.Focus;
            if (feather.IsTurning || session.Focus.IsFocusHidden || id is null || id.IsInTopBar || settingsSheen.XamlRoot is null)
            {
                settingsSheen.SetTarget(null);
                return;
            }
            settingsSheen.SetTarget(session.ResolveLensTarget(settingsSheen, id));
        }
        void OnSettingsPress(int serial)
        {
            if (session.Focus.Focus is { IsInTopBar: false }) settingsSheen.TriggerPress(serial);
        }
        scroller.ViewChanged += (_, _) =>
        {
            session.Focus.NoteScroll();
            turn.OnScrollOffsetChanged?.Invoke(scroller.VerticalOffset);
            UpdateSettingsSheen();
        };
        if (turn.AnimateCascade) TheatreAnimations.AnimateCascade(rightStack, 2);
        Grid.SetColumn(scroller, 1);
        root.Children.Add(scroller);

        session.Focus.SetPageRows(settingsKey, focusRows);
        feather.TurningEnded += UpdateSettingsSheen;
        root.Loaded += (_, _) =>
        {
            session.Focus.Changed += UpdateSettingsSheen;
            session.PressTriggered += OnSettingsPress;
            if (turn.InitialScrollOffset > 0) scroller.ChangeView(null, turn.InitialScrollOffset, null, disableAnimation: true);
            root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
            {
                feather.FlushArrival(root);
                UpdateSettingsSheen();
            });
        };
        root.Unloaded += (_, _) =>
        {
            feather.TurningEnded -= UpdateSettingsSheen;
            session.Focus.Changed -= UpdateSettingsSheen;
            session.PressTriggered -= OnSettingsPress;
        };
        return root;
    }

    private static StackPanel SettingsGroup(string title, IEnumerable<UIElement> rows)
    {
        var group = new StackPanel { Spacing = 6 };
        group.Children.Add(new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            CharacterSpacing = 120,
            Foreground = TheatreTokens.SecondaryTextBrush,
            Margin = new Thickness(14, 0, 0, 4),
        });
        foreach (var row in rows) group.Children.Add(row);
        return group;
    }

    private static Border SettingsActionRow(TheatreSession session, TheatreFocusId id, string title, string? subtitle, bool isDestructive = false, Action? onActivate = null)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(isDestructive ? Windows.UI.Color.FromArgb(255, 255, 105, 97) : Colors.White),
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            stack.Children.Add(new TextBlock { Text = subtitle, FontSize = 13, Foreground = TheatreTokens.SecondaryTextBrush, TextWrapping = TextWrapping.Wrap });
        }
        return SettingsRowContainer(session, id, stack, () => onActivate?.Invoke());
    }

    private static Border SettingsToggleRow(TheatreSession session, TheatreFocusId id, string title, string subtitle, bool isChecked, Action onToggle)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labels = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White) },
                new TextBlock { Text = subtitle, FontSize = 13, Foreground = TheatreTokens.SecondaryTextBrush, TextWrapping = TextWrapping.Wrap },
            },
        };
        grid.Children.Add(labels);

        var knob = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(isChecked ? Colors.Black : Colors.White),
            HorizontalAlignment = isChecked ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var pill = new Border
        {
            Width = 50,
            Height = 28,
            Padding = new Thickness(3),
            CornerRadius = new CornerRadius(14),
            Background = isChecked ? new SolidColorBrush(Colors.White) : TheatreTokens.GlassSurfaceBrush(0.22),
            VerticalAlignment = VerticalAlignment.Center,
            Child = knob,
        };
        Grid.SetColumn(pill, 1);
        grid.Children.Add(pill);

        return SettingsRowContainer(session, id, grid, onToggle);
    }

    private static Border SettingsLinkRow(TheatreSession session, TheatreFocusId id, string title, string url)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Center });
        var icon = new FontIcon { FontSize = 15, Glyph = "\uE8A7", Foreground = TheatreTokens.SecondaryTextBrush };
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);
        return SettingsRowContainer(session, id, grid, () => SongActions.Open(url));
    }

    private static Border SettingsInfoRow(string label, string value)
    {
        var grid = new Grid { Padding = new Thickness(16, 10, 16, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = label, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White) });
        var val = new TextBlock { Text = value, FontSize = 14, Foreground = TheatreTokens.SecondaryTextBrush };
        Grid.SetColumn(val, 1);
        grid.Children.Add(val);
        return new Border { Child = grid };
    }

    private static Border SettingsRowContainer(TheatreSession session, TheatreFocusId id, UIElement child, Action onActivate)
    {
        var border = new Border
        {
            Padding = new Thickness(16, 12, 16, 12),
            CornerRadius = new CornerRadius(TheatreTokens.RowCornerRadius),
            BorderThickness = new Thickness(1.5),
            Child = child,
        };
        void ApplyVisual(bool focused)
        {
            border.Background = focused ? TheatreTokens.FocusedRowFillBrush : TheatreTokens.SubtleRowFillBrush;
            border.BorderBrush = focused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(Colors.Transparent);
            TheatreAnimations.AnimateSpringScale(border, focused ? 1.015f : 1.0f, 0.5, 0.5, 0.76f, 0.24);
        }
        ApplyVisual(false);
        TheatreItemWiring.Attach(
            border,
            session,
            id,
            _ =>
            {
                TheatreAnimations.AnimatePressBounce(border, session.Focus.IsFocused(id) ? 1.015f : 1.0f);
                onActivate();
            },
            ApplyVisual,
            cornerRadius: TheatreTokens.RowCornerRadius);
        return border;
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private async Task LoadDetailAsync<T>(string key, Func<Task<T>> load, Action<LoadState<T>> setState)
    {
        try
        {
            var value = await load();
            if (_detailKey != key) return;
            setState(new LoadState<T>.Loaded(value));
        }
        catch (Exception error)
        {
            if (_detailKey != key) return;
            setState(new LoadState<T>.Failed(AppError.From(error)));
        }
        RequestRender();
    }

    private async Task SignInFromTheatreAsync(TheatreSession session)
    {
        try
        {
            await AppServices.Account.SignInAsync(url => Windows.System.Launcher.LaunchUriAsync(url).AsTask(), CancellationToken.None);
            App.MainWindow?.Activate();
        }
        catch (AppError error) when (error.Kind != AppErrorKind.SignInCancelled)
        {
            session.Notice(error);
        }
        catch (AppError) { }
    }

    private static void PlayShuffled(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return;
        if (!AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
        AppServices.Player.Play(tracks);
    }

    private static List<TheatreButtonSpec> ListButtons(string prefix, IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return [];
        return
        [
            new(new TheatreFocusId.Action($"{prefix}-play"), "Play", _ => AppServices.Player.Play(tracks), "\uE768", IsProminent: true),
            new(new TheatreFocusId.Action($"{prefix}-shuffle"), "Shuffle", _ => PlayShuffled(tracks), "\uE8B1"),
        ];
    }

    private TheatreTileSpec TrackTile(TheatreSession session, string row, int index, Track track, IReadOnlyList<Track> queue, string? badge = null) =>
        new(
            new TheatreFocusId.Item(row, index),
            track.Title,
            kind =>
            {
                if (kind == TheatreActionKind.More) session.ShowTrackMenu(track);
                else
                {
                    if (kind == TheatreActionKind.Alternate && !AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
                    AppServices.Player.Play(queue, index);
                }
            },
            track.Artist,
            track.LargeArtworkUrl ?? track.ArtworkUrl,
            Badge: badge,
            IsCurrent: track.IsSameSong(AppServices.Player.CurrentTrack));

    private TheatreTileSpec PlaylistTile(TheatreSession session, string row, int index, Playlist playlist) =>
        new(
            new TheatreFocusId.Item(row, index),
            playlist.Title,
            kind =>
            {
                if (kind == TheatreActionKind.More) session.ShowPlaylistMenu(playlist);
                else if (kind == TheatreActionKind.Alternate) _ = PlayPlaylistShuffledAsync(session, playlist);
                else session.Router.Show(new TheatrePage.PlaylistDetail(playlist));
            },
            Songs.Count(playlist.ItemCount),
            playlist.LargeArtworkUrl ?? playlist.ArtworkUrl,
            SymbolGlyph: "\uE90B");

    private async Task PlayPlaylistShuffledAsync(TheatreSession session, Playlist playlist)
    {
        try
        {
            var entries = await AppServices.Library.EntriesAsync(playlist);
            var tracks = entries.Select(e => e.Track).ToList();
            if (tracks.Count > 0) PlayShuffled(tracks);
        }
        catch (Exception error)
        {
            session.Notice(AppError.From(error));
        }
    }

    private TheatreSongRowSpec SongRow(
        TheatreSession session,
        string rowId,
        int index,
        Track track,
        IReadOnlyList<Track> queue,
        int? leadingNumber = null,
        bool hideArtist = false,
        bool hideAlbum = false,
        string? detailOverride = null,
        Playlist? playlistContext = null,
        Action? onRemoveFromPlaylist = null) =>
        new(
            new TheatreFocusId.Item(rowId, index),
            track.Title,
            kind =>
            {
                if (kind == TheatreActionKind.More)
                {
                    session.ShowTrackMenu(track, hideAlbum: hideAlbum, playlistContext: playlistContext, onRemoveFromPlaylist: onRemoveFromPlaylist);
                }
                else
                {
                    if (kind == TheatreActionKind.Alternate && !AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
                    AppServices.Player.Play(queue, index);
                }
            },
            hideArtist ? null : track.Artist,
            leadingNumber is null ? track.ArtworkUrl : null,
            leadingNumber,
            detailOverride ?? (track.Duration > 0 ? track.DurationText : null),
            track.IsSameSong(AppServices.Player.CurrentTrack));

    private static string RelativeTimeText(long playedAtMillis, long nowMillis)
    {
        if (playedAtMillis <= 0) return "";
        var elapsed = TimeSpan.FromMilliseconds(Math.Max(0, nowMillis - playedAtMillis));
        if (elapsed.TotalMinutes < 1) return "Just now";
        if (elapsed.TotalHours < 1) return $"{(int)elapsed.TotalMinutes}m ago";
        if (elapsed.TotalDays < 1) return $"{(int)elapsed.TotalHours}h ago";
        if (elapsed.TotalDays < 7) return $"{(int)elapsed.TotalDays}d ago";
        return DateTimeOffset.FromUnixTimeMilliseconds(playedAtMillis).LocalDateTime.ToString("MMM d");
    }
}

file static class PlayerControllerExtensions
{
    public static bool isShuffledSafe(this PlayerController player) => player.IsShuffled;
}
