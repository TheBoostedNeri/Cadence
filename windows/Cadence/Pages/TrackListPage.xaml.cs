using Cadence.Core.Models;
using Cadence.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>What a <see cref="TrackListPage"/> shows: a list of songs loaded on demand.</summary>
public sealed record TrackListSource(
    string Title,
    string Eyebrow,
    Func<CancellationToken, Task<IReadOnlyList<Track>>> Load,
    string? Subtitle = null,
    string Glyph = "",
    string LoadingMessage = "Loading songs…",
    string EmptyTitle = "No Songs Here Yet",
    string EmptyMessage = "",
    bool ShowsAlbum = false);

/// <summary>A full list of songs: See All on a shelf, a genre chart, Liked Music.</summary>
public sealed partial class TrackListPage : Page
{
    private TrackListSource? _source;
    private CancellationTokenSource? _loading;

    public TrackListPage()
    {
        InitializeComponent();
        var addAll = new Button { Content = "Add to Playlist…" };
        addAll.Click += (_, _) => { if (Header.Tracks.Count > 0) _ = Helpers.Dialogs.AddToPlaylistAsync(Header.Tracks); };
        Header.AddButton(addAll);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _source = e.Parameter as TrackListSource;
        if (_source is null) return;
        Header.Eyebrow = _source.Eyebrow.ToUpperInvariant();
        Header.Title = _source.Title;
        Header.Subtitle = _source.Subtitle;
        Header.PlaceholderGlyph = _source.Glyph;
        Songs.ShowsAlbum = _source.ShowsAlbum;
        _ = LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _loading?.Cancel();

    private async Task LoadAsync()
    {
        if (_source is not { } source) return;
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        Status.ShowLoading(source.LoadingMessage);
        try
        {
            var tracks = await source.Load(loading.Token);
            if (loading.IsCancellationRequested) return;
            Songs.Tracks = tracks;
            Header.Show(tracks);
            Header.ArtworkUrl = tracks.FirstOrDefault() is { } first ? first.LargeArtworkUrl ?? first.ArtworkUrl : null;
            Header.Detail = Core.Models.Songs.Count(tracks.Count);
            if (tracks.Count == 0) Status.ShowMessage(source.Glyph, source.EmptyTitle, source.EmptyMessage);
            else Status.Hide();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Status.ShowError(AppError.From(error), () => _ = LoadAsync());
        }
    }
}
