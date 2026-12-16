using System.Globalization;
using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>An artist from Apple's catalog: their latest release, top songs and discography.</summary>
public sealed partial class ArtistPage : Page
{
    private const int TopSongsShown = 10;

    private Track? _seed;
    private Artist? _artist;

    public ArtistPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _seed = e.Parameter as Track;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_seed is null) return;
        Body.Visibility = Visibility.Collapsed;
        Status.ShowLoading("Finding the artist…");
        try
        {
            _artist = await AppServices.Catalog.ArtistOfAsync(_seed);
        }
        catch (Exception error)
        {
            Status.ShowError(AppError.From(error), () => _ = LoadAsync());
            return;
        }
        if (_artist is not { } artist)
        {
            Status.ShowMessage("", "No Artist Found", "Apple's music catalog doesn't list this artist.");
            return;
        }
        Status.Hide();
        Body.Visibility = Visibility.Visible;
        NameText.Text = artist.Name;
        GenreText.Text = artist.Genre ?? "";
        PlayButton.IsEnabled = artist.Tracks.Count > 0;
        // Apple's catalog has no artist photos, so their latest release stands in.
        ArtistArtwork.Source = Images.Medium(artist.LatestRelease?.LargeArtworkUrl ?? artist.Tracks.FirstOrDefault()?.ArtworkUrl);

        if (artist.LatestRelease is { } latest)
        {
            LatestPanel.Visibility = Visibility.Visible;
            LatestArtwork.Source = Images.Medium(latest.LargeArtworkUrl ?? latest.ArtworkUrl);
            LatestTitle.Text = latest.Title;
            LatestDate.Text = ReleaseDateText(latest.ReleaseDate);
            LatestCount.Text = latest.TrackCount is { } count ? Core.Models.Songs.Count(count) : "";
            AutomationProperties(latest);
        }
        else
        {
            LatestPanel.Visibility = Visibility.Collapsed;
        }

        TopSongs.Tracks = artist.Tracks.Take(TopSongsShown).ToList();
        TopSongs.PlayHandler = (_, index) => AppServices.Player.Play(artist.Tracks, index);
        SeeAllButton.Visibility = artist.Tracks.Count > TopSongsShown ? Visibility.Visible : Visibility.Collapsed;
        ShowReleases(AlbumsSection, Albums, artist.Albums);
        ShowReleases(SinglesSection, Singles, artist.Singles);
        ShowReleases(AppearsOnSection, AppearsOn, artist.AppearsOn);
    }

    private void AutomationProperties(AlbumSummary latest) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(LatestButton, $"Latest Release, {latest.Title}");

    private static string ReleaseDateText(string? date) =>
        DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed.ToString("d MMM yyyy", CultureInfo.CurrentCulture).ToUpperInvariant()
            : "";

    private static void ShowReleases(FrameworkElement section, GridView grid, IReadOnlyList<AlbumSummary> releases)
    {
        section.Visibility = releases.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        grid.ItemsSource = releases;
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_artist is not { Tracks.Count: > 0 } artist) return;
        if (AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
        AppServices.Player.Play(artist.Tracks);
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        if (_artist is not { Tracks.Count: > 0 } artist) return;
        AppServices.Player.Play(artist.Tracks, Random.Shared.Next(artist.Tracks.Count));
        if (!AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
    }

    private void SeeAll_Click(object sender, RoutedEventArgs e)
    {
        if (_artist is not { } artist) return;
        Navigator.Navigate(typeof(TrackListPage), new TrackListSource(
            artist.Name,
            "Top Songs",
            _ => Task.FromResult(artist.Tracks),
            ShowsAlbum: true));
    }

    private void Latest_Click(object sender, RoutedEventArgs e)
    {
        if (_artist?.LatestRelease is { } latest) Navigator.Navigate(typeof(AlbumPage), latest);
    }

    private void Release_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AlbumSummary release) Navigator.Navigate(typeof(AlbumPage), release);
    }
}
