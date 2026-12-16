using System.ComponentModel;
using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>
/// Home, as in the Kotlin apps: a hero with the song to play next, then shelves. Personal shelves
/// with an account connected; a connect prompt and Trending otherwise. Each shelf loads and fails
/// on its own, so one problem never blanks the whole page.
/// </summary>
public sealed partial class HomePage : Page
{
    /// <summary>How many recent plays the hero's Play queues up, newest first.</summary>
    private const int RecentsLimit = 12;
    private const int PlaylistTiles = 8;
    /// <summary>How many plays put a song On Repeat.</summary>
    private const int OnRepeatMinPlays = 2;
    private const int ShelfLimit = 20;

    private IReadOnlyList<Track> _heroTracks = [];
    private LoadState<IReadOnlyList<Track>> _liked = new LoadState<IReadOnlyList<Track>>.Idle();
    private LoadState<IReadOnlyList<Track>> _subscriptions = new LoadState<IReadOnlyList<Track>>.Idle();
    private LoadState<IReadOnlyList<AddedTrack>> _recentlyAdded = new LoadState<IReadOnlyList<AddedTrack>>.Idle();
    private string? _firstName;
    private bool _hasLoaded;
    /// <summary>Bumped on sign-out, so loads for the old account are dropped.</summary>
    private int _generation;

    public HomePage()
    {
        InitializeComponent();
        Trending.Subtitle = AppServices.YouTube.ChartDescription;
        Trending.ActionClicked += () => Navigator.Navigate(typeof(DiscoverPage));
        Liked.ActionClicked += () => Navigator.Navigate(typeof(TrackListPage), LikedSource());
        RecentlyAdded.ActionClicked += () => Navigator.Navigate(typeof(TrackListPage), new TrackListSource(
            "Recently Added",
            "Your Playlists",
            _ => Task.FromResult<IReadOnlyList<Track>>(_recentlyAdded.ValueOrDefault?.Select(added => added.Track).ToList() ?? []),
            "New in your playlists",
            ""));
        AppServices.Account.SignedInChanged += () => DispatcherQueue.TryEnqueue(() =>
        {
            _generation += 1;
            _hasLoaded = false;
            _firstName = null;
            _liked = new LoadState<IReadOnlyList<Track>>.Idle();
            _subscriptions = new LoadState<IReadOnlyList<Track>>.Idle();
            _recentlyAdded = new LoadState<IReadOnlyList<AddedTrack>>.Idle();
            if (ReferenceEquals(Frame?.Content, this)) LoadIfNeeded();
            ShowAll();
        });
    }

    public static TrackListSource LikedSource() => new(
        "Liked Music",
        "Playlist",
        cancellation => AppServices.YouTube.LikedMusicAsync(cancellation),
        "Songs you've liked on YouTube",
        "",
        EmptyTitle: "No Liked Songs Yet",
        EmptyMessage: "Like songs in Now Playing and they'll show up here.");

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        AppServices.Recents.PropertyChanged += OnRecentsChanged;
        AppServices.Library.PropertyChanged += OnLibraryChanged;
        DiscoverModel.Changed += ShowAll;
        LoadIfNeeded();
        _ = DiscoverModel.LoadTrendingAsync();
        ShowAll();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        AppServices.Recents.PropertyChanged -= OnRecentsChanged;
        AppServices.Library.PropertyChanged -= OnLibraryChanged;
        DiscoverModel.Changed -= ShowAll;
    }

    private void OnRecentsChanged(object? sender, PropertyChangedEventArgs e) => ShowAll();

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e) => ShowAll();

    // Loading

    private void LoadIfNeeded()
    {
        if (_hasLoaded || !AppServices.Account.IsSignedIn) return;
        _ = LoadAsync(force: false);
    }

    private async Task LoadAsync(bool force)
    {
        _hasLoaded = true;
        var generation = _generation;
        bool IsCurrent() => generation == _generation;
        await Task.WhenAll(
            Shelf(() => _liked, state => _liked = state, force, IsCurrent, () => AppServices.YouTube.LikedMusicAsync()),
            Shelf(() => _subscriptions, state => _subscriptions = state, force, IsCurrent, () => AppServices.YouTube.NewFromSubscriptionsAsync()),
            LoadFirstNameAsync(force, IsCurrent),
            LoadRecentlyAddedAsync(force, IsCurrent));
    }

    private async Task LoadFirstNameAsync(bool force, Func<bool> isCurrent)
    {
        if (_firstName is not null && !force) return;
        var name = await AppServices.YouTube.ProfileFirstNameAsync();
        if (!isCurrent()) return;
        _firstName = name;
        ShowGreeting();
    }

    /// <summary>Recently Added reads the playlists, so it waits for them.</summary>
    private async Task LoadRecentlyAddedAsync(bool force, Func<bool> isCurrent)
    {
        var library = AppServices.Library;
        if (force || !library.Playlists.IsLoaded) await library.LoadPlaylistsAsync();
        if (!isCurrent()) return;
        var playlists = library.Playlists.ValueOrDefault ?? [];
        if (playlists.Count == 0)
        {
            _recentlyAdded = new LoadState<IReadOnlyList<AddedTrack>>.Loaded([]);
            ShowAll();
            return;
        }
        await Shelf(() => _recentlyAdded, state => _recentlyAdded = state, force, isCurrent, () => AppServices.YouTube.RecentlyAddedAsync(playlists));
    }

    /// <summary>Loads a shelf, leaving what's shown in place while it refreshes.</summary>
    private async Task Shelf<T>(Func<LoadState<T>> current, Action<LoadState<T>> set, bool force, Func<bool> isCurrent, Func<Task<T>> load)
    {
        var hasContent = current().IsLoaded;
        if (hasContent && !force) return;
        if (!hasContent)
        {
            set(new LoadState<T>.Loading());
            ShowAll();
        }
        try
        {
            var value = await load();
            if (!isCurrent()) return;
            set(new LoadState<T>.Loaded(value));
        }
        catch (Exception error)
        {
            if (!isCurrent()) return;
            if (hasContent) _ = Navigator.ShowErrorAsync(AppError.From(error));
            else set(new LoadState<T>.Failed(AppError.From(error)));
        }
        ShowAll();
    }

    // Showing

    private void ShowAll()
    {
        var isSignedIn = AppServices.Account.IsSignedIn;
        ShowGreeting();
        ShowHero(isSignedIn);
        ConnectCard.Visibility = isSignedIn || !AppServices.Account.IsConfigured ? Visibility.Collapsed : Visibility.Visible;

        RecentlyAdded.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        Liked.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        Subscriptions.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        if (isSignedIn)
        {
            RecentlyAdded.Show(Map(_recentlyAdded, added => added.Select(item => item.Track).ToList()), () => _ = LoadAsync(force: true));
            Liked.Show(Map(_liked, tracks => tracks.Take(ShelfLimit).ToList()), () => _ = LoadAsync(force: true));
            Subscriptions.Show(_subscriptions, () => _ = LoadAsync(force: true));
        }

        var playlists = isSignedIn ? AppServices.Library.Playlists.ValueOrDefault ?? [] : [];
        PlaylistsSection.Visibility = playlists.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Playlists.ItemsSource = playlists.Take(PlaylistTiles).ToList();

        OnRepeat.ShowTracks(AppServices.Recents.Plays
            .Where(play => play.PlayCount >= OnRepeatMinPlays)
            .OrderByDescending(play => play.PlayCount)
            .Take(ShelfLimit)
            .Select(play => play.Track)
            .ToList());
        Trending.Show(Map(DiscoverModel.Trending, tracks => tracks.Take(ShelfLimit).ToList()), () => _ = DiscoverModel.LoadTrendingAsync(force: true));
    }

    private static LoadState<IReadOnlyList<Track>> Map<T>(LoadState<T> state, Func<T, IReadOnlyList<Track>> map) => state switch
    {
        LoadState<T>.Loaded loaded => new LoadState<IReadOnlyList<Track>>.Loaded(map(loaded.Value)),
        LoadState<T>.Failed failed => new LoadState<IReadOnlyList<Track>>.Failed(failed.Error),
        LoadState<T>.Loading => new LoadState<IReadOnlyList<Track>>.Loading(),
        _ => new LoadState<IReadOnlyList<Track>>.Idle(),
    };

    private void ShowGreeting()
    {
        var greeting = DateTime.Now.Hour switch
        {
            < 5 => "Good evening",
            < 12 => "Good morning",
            < 17 => "Good afternoon",
            _ => "Good evening",
        };
        Greeting.Text = _firstName is null || !AppServices.Account.IsSignedIn ? greeting : $"{greeting}, {_firstName}";
    }

    private void ShowHero(bool isSignedIn)
    {
        var recent = AppServices.Recents.Plays.Take(RecentsLimit).Select(play => play.Track).ToList();
        var liked = isSignedIn ? _liked.ValueOrDefault ?? [] : [];
        var trending = DiscoverModel.Trending.ValueOrDefault ?? [];
        (string Eyebrow, IReadOnlyList<Track> Tracks)? hero =
            recent.Count > 0 ? ("PICK UP WHERE YOU LEFT OFF", recent)
            : liked.Count > 0 ? ("FROM YOUR LIKED MUSIC", liked)
            : trending.Count > 0 ? ("TRENDING NOW", trending)
            : null;
        if (hero is not { } feature)
        {
            Hero.Visibility = Visibility.Collapsed;
            return;
        }
        var first = feature.Tracks[0];
        if (Hero.Visibility == Visibility.Collapsed || _heroTracks.FirstOrDefault()?.Id != first.Id)
        {
            HeroArtwork.Source = Images.From(first.LargeArtworkUrl ?? first.ArtworkUrl);
        }
        _heroTracks = feature.Tracks;
        Hero.Visibility = Visibility.Visible;
        HeroEyebrow.Text = feature.Eyebrow;
        HeroTitle.Text = first.Title;
        HeroArtist.Text = first.Artist;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(HeroPlayButton, $"Play {first.Title}");
    }

    // Actions

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (AppServices.Account.IsSignedIn) _ = LoadAsync(force: true);
        _ = DiscoverModel.LoadTrendingAsync(force: true);
    }

    private void HeroPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_heroTracks.Count > 0) AppServices.Player.Play(_heroTracks);
    }

    private void Connect_Click(object sender, RoutedEventArgs e) => Navigator.Navigate(typeof(SettingsPage));

    private void AllPlaylists_Click(object sender, RoutedEventArgs e) => Navigator.Navigate(typeof(PlaylistsPage));

    private void Playlist_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Playlist playlist) Navigator.Navigate(typeof(PlaylistPage), playlist);
    }
}
