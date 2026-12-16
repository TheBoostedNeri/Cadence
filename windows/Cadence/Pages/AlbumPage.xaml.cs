using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>An album from Apple's catalog: the one a song is on, or one picked on an artist's page.</summary>
public sealed partial class AlbumPage : Page
{
    private object? _source;
    private Album? _album;

    public AlbumPage()
    {
        InitializeComponent();
        Header.Eyebrow = "ALBUM";
        Header.SubtitleLinkClicked += () =>
        {
            if (_album?.Tracks.FirstOrDefault() is { } first) Navigator.Navigate(typeof(ArtistPage), first);
        };
        var addAll = new Button { Content = "Add to Playlist…" };
        addAll.Click += (_, _) => { if (_album is { } album) _ = Dialogs.AddToPlaylistAsync(album.Tracks); };
        Header.AddButton(addAll);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _source = e.Parameter;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        Status.ShowLoading("Finding the album…");
        Header.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        try
        {
            _album = _source switch
            {
                Track track => await AppServices.Catalog.AlbumContainingAsync(track),
                AlbumSummary summary => await AppServices.Catalog.AlbumAsync(summary.Id),
                string id => await AppServices.Catalog.AlbumAsync(id),
                _ => null,
            };
        }
        catch (Exception error)
        {
            Status.ShowError(AppError.From(error), () => _ = LoadAsync());
            return;
        }
        if (_album is not { } album)
        {
            Status.ShowMessage("", "No Album Found", "Apple's music catalog doesn't list an album for this song.");
            return;
        }
        Status.Hide();
        Header.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
        Header.Title = album.Title;
        Header.SubtitleLinkText = album.Artist;
        Header.Detail = string.Join(" · ", new[] { album.ReleaseYear?.ToString(), Core.Models.Songs.Count(album.Tracks.Count) }.OfType<string>());
        Header.ArtworkUrl = album.LargeArtworkUrl ?? album.ArtworkUrl;
        Header.Show(album.Tracks);
        Songs.Tracks = album.Tracks;
    }
}
