using Cadence.Core.Catalog;
using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>Genres to browse, from Apple's charts, and YouTube's trending music.</summary>
public sealed partial class DiscoverPage : Page
{
    public DiscoverPage()
    {
        InitializeComponent();
        Genres.ItemsSource = MusicGenre.All;
        Trending.Subtitle = AppServices.YouTube.ChartDescription;
        Trending.ActionClicked += () => Navigator.Navigate(typeof(TrackListPage), TrendingSource());
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        // The chart is shared with Home, which may have loaded it already.
        DiscoverModel.Changed += Show;
        Show();
        _ = DiscoverModel.LoadTrendingAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => DiscoverModel.Changed -= Show;

    private void Show() => Trending.Show(DiscoverModel.Trending, () => _ = DiscoverModel.LoadTrendingAsync(force: true));

    /// <summary>Trending Now, shared with Home.</summary>
    public static TrackListSource TrendingSource() => new(
        "Trending Now",
        "Chart",
        async cancellation => await DiscoverModel.TrendingAsync(cancellation),
        AppServices.YouTube.ChartDescription,
        "");

    private void Genre_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not MusicGenre genre) return;
        Navigator.Navigate(typeof(TrackListPage), new TrackListSource(
            genre.Name,
            "Genre",
            cancellation => AppServices.Catalog.TopSongsAsync(genre, cancellation),
            "Top songs in your region",
            genre.Glyph,
            $"Finding {genre.Name} songs…",
            "No Songs Here Yet",
            $"Apple has no {genre.Name} chart for your region. Try another genre."));
    }

}

/// <summary>YouTube's trending chart, loaded once and shared by Home and Discover.</summary>
public static class DiscoverModel
{
    public static LoadState<IReadOnlyList<Track>> Trending { get; private set; } = new LoadState<IReadOnlyList<Track>>.Idle();

    public static event Action? Changed;

    private static Task<IReadOnlyList<Track>>? _loading;

    public static async Task<IReadOnlyList<Track>> TrendingAsync(CancellationToken cancellation = default)
    {
        await LoadTrendingAsync();
        return Trending.ValueOrDefault ?? throw (Trending as LoadState<IReadOnlyList<Track>>.Failed)?.Error ?? new AppError(AppErrorKind.Network);
    }

    public static async Task LoadTrendingAsync(bool force = false)
    {
        if (Trending.IsLoaded && !force) return;
        if (_loading is { } running)
        {
            try { await running; } catch { }
            return;
        }
        if (!Trending.IsLoaded) Set(new LoadState<IReadOnlyList<Track>>.Loading());
        var loading = _loading = AppServices.YouTube.TrendingMusicAsync();
        try
        {
            Set(new LoadState<IReadOnlyList<Track>>.Loaded(await loading));
        }
        catch (Exception error)
        {
            if (!Trending.IsLoaded) Set(new LoadState<IReadOnlyList<Track>>.Failed(AppError.From(error)));
        }
        finally
        {
            _loading = null;
        }
    }

    private static void Set(LoadState<IReadOnlyList<Track>> state)
    {
        Trending = state;
        Changed?.Invoke();
    }
}
