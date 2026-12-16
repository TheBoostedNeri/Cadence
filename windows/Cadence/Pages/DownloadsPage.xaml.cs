using System.ComponentModel;
using Cadence.Core.Downloads;
using Cadence.Core.Models;
using Cadence.Core.Text;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>Songs saved on this computer, newest first. It reads only the saved list, so it works
/// offline.</summary>
public sealed partial class DownloadsPage : Page
{
    private IReadOnlyList<Track> _tracks = [];

    public DownloadsPage()
    {
        InitializeComponent();
        Songs.MenuExtras = track => [SongActions.Item("Remove Download", "", () => AppServices.Downloads.Remove(track))];
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        AppServices.Downloads.PropertyChanged += OnDownloadsChanged;
        Show();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => AppServices.Downloads.PropertyChanged -= OnDownloadsChanged;

    private void OnDownloadsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DownloadStore.Songs)) Show();
    }

    private void Show()
    {
        var downloads = AppServices.Downloads;
        _tracks = downloads.Songs.Select(song => song.Track).ToList();
        Songs.Tracks = _tracks;
        RemoveAllButton.IsEnabled = _tracks.Count > 0;
        Actions.Visibility = _tracks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SummaryText.Text = $"{Core.Models.Songs.Count(_tracks.Count)} · {FileSize.Format(downloads.TotalBytes)}";
        if (_tracks.Count == 0)
        {
            Status.ShowMessage("", "No Downloads",
                "Choose Download from a song's menu, or Download All on a playlist, to listen without a connection.");
        }
        else
        {
            Status.Hide();
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
        AppServices.Player.Play(_tracks, 0);
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        if (_tracks.Count == 0) return;
        // A random first song, then shuffle carries on through the rest.
        AppServices.Player.Play(_tracks, Random.Shared.Next(_tracks.Count));
        if (!AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
    }

    private async void RemoveAll_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmRemoveAllDownloadsAsync()) AppServices.Downloads.RemoveAll();
    }
}
