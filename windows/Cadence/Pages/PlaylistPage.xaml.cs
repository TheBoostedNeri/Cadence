using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>One of the user's playlists: its songs, which can be removed, and Rename and Delete.</summary>
public sealed partial class PlaylistPage : Page
{
    private Playlist? _playlist;
    private List<PlaylistEntry> _entries = [];

    public PlaylistPage()
    {
        InitializeComponent();
        Header.Eyebrow = "PLAYLIST";
        Header.PlaceholderGlyph = "";
        Header.IsArtworkWide = true;
        var more = new Button { Content = new FontIcon { Glyph = "", FontSize = 14 } };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, "More");
        more.Click += (_, _) =>
        {
            if (_playlist is not { } playlist) return;
            var menu = PlaylistsPage.PlaylistMenu(playlist, afterDelete: () => { if (Frame.CanGoBack) Frame.GoBack(); });
            // Download All, on a playlist's own page.
            if (SongActions.DownloadListItem(Header.Tracks) is { } download)
            {
                menu.Items.Insert(0, new MenuFlyoutSeparator());
                menu.Items.Insert(0, download);
            }
            menu.ShowAt(more);
        };
        Header.AddButton(more);
        Songs.MenuExtras = track =>
        [
            SongActions.Item("Remove from Playlist", "", () => _ = RemoveAsync(track)),
        ];
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _playlist = e.Parameter as Playlist;
        AppServices.Library.PropertyChanged += OnLibraryChanged;
        ShowPlaylist();
        _ = LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => AppServices.Library.PropertyChanged -= OnLibraryChanged;

    // A rename shows straight away.
    private void OnLibraryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowPlaylist();

    private void ShowPlaylist()
    {
        if (_playlist is null) return;
        var playlist = _playlist = AppServices.Library.Current(_playlist);
        Header.Title = playlist.Title;
        Header.Subtitle = playlist.Summary.Length > 0 ? playlist.Summary : null;
        Header.Detail = $"{playlist.Privacy} · {playlist.CountText}";
        Header.ArtworkUrl = playlist.LargeArtworkUrl ?? playlist.ArtworkUrl;
    }

    private async Task LoadAsync()
    {
        if (_playlist is not { } playlist) return;
        Status.ShowLoading("Loading songs…");
        try
        {
            _entries = (await AppServices.Library.EntriesAsync(playlist)).ToList();
            ShowEntries();
        }
        catch (Exception error)
        {
            Status.ShowError(AppError.From(error), () => _ = LoadAsync());
        }
    }

    private void ShowEntries()
    {
        var tracks = _entries.Select(entry => entry.Track).ToList();
        Songs.Tracks = tracks;
        Header.Show(tracks);
        if (_entries.Count == 0) Status.ShowMessage("", "This Playlist Is Empty", "Right-click any song in Home, Search or Recents to add it here.");
        else Status.Hide();
    }

    private async Task RemoveAsync(Track track)
    {
        if (_playlist is not { } playlist || _entries.FirstOrDefault(entry => entry.Track == track) is not { } entry) return;
        try
        {
            await AppServices.Library.RemoveAsync(entry, playlist);
            _entries.Remove(entry);
            ShowEntries();
        }
        catch (Exception error)
        {
            await Navigator.ShowErrorAsync(AppError.From(error));
        }
    }
}
