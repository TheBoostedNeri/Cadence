using System.ComponentModel;
using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>The user's YouTube playlists, and Liked Music.</summary>
public sealed partial class PlaylistsPage : Page
{
    public PlaylistsPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        AppServices.Library.PropertyChanged += OnLibraryChanged;
        AppServices.Account.SignedInChanged += OnSignedInChanged;
        DownloadsButton.Visibility = AppServices.Downloads.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        Show();
        if (AppServices.Account.IsSignedIn && AppServices.Library.Playlists is LoadState<IReadOnlyList<Playlist>>.Idle)
        {
            _ = AppServices.Library.LoadPlaylistsAsync();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        AppServices.Library.PropertyChanged -= OnLibraryChanged;
        AppServices.Account.SignedInChanged -= OnSignedInChanged;
    }

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Core.Library.LibraryStore.RefreshError) && AppServices.Library.RefreshError is { } error)
        {
            AppServices.Library.RefreshError = null;
            _ = Navigator.ShowErrorAsync(error);
        }
        Show();
    }

    private void OnSignedInChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        Show();
        if (AppServices.Account.IsSignedIn) _ = AppServices.Library.LoadPlaylistsAsync();
    });

    private void Show()
    {
        var isSignedIn = AppServices.Account.IsSignedIn;
        NewPlaylistButton.IsEnabled = isSignedIn;
        RefreshButton.IsEnabled = isSignedIn;
        LikedButton.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        if (!isSignedIn)
        {
            Playlists.ItemsSource = null;
            Status.ShowMessage(
                "",
                "Your Playlists",
                "Connect your YouTube account to see your liked music, your playlists and new releases from channels you subscribe to.",
                "Connect Account",
                () => Navigator.Navigate(typeof(SettingsPage)));
            return;
        }
        switch (AppServices.Library.Playlists)
        {
            case LoadState<IReadOnlyList<Playlist>>.Loaded { Value: var playlists }:
                Playlists.ItemsSource = playlists;
                if (playlists.Count == 0)
                {
                    Status.ShowMessage("", "No Playlists Yet", "Create a playlist, then right-click any song to add it.", "New Playlist", () => _ = Dialogs.NewPlaylistAsync());
                }
                else
                {
                    Status.Hide();
                }
                break;
            case LoadState<IReadOnlyList<Playlist>>.Failed { Error: var error }:
                Playlists.ItemsSource = null;
                Status.ShowError(error, () => _ = AppServices.Library.LoadPlaylistsAsync());
                break;
            default:
                Status.ShowLoading("Loading your playlists…");
                break;
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = AppServices.Library.LoadPlaylistsAsync();

    private void NewPlaylist_Click(object sender, RoutedEventArgs e) => _ = Dialogs.NewPlaylistAsync();

    private void Downloads_Click(object sender, RoutedEventArgs e) => Navigator.Navigate(typeof(DownloadsPage));

    private void Liked_Click(object sender, RoutedEventArgs e) => Navigator.Navigate(typeof(TrackListPage), HomePage.LikedSource());

    private void Playlist_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Playlist playlist) Navigator.Navigate(typeof(PlaylistPage), playlist);
    }

    /// <summary>Each tile's right-click menu: Rename… and Delete Playlist….</summary>
    private void Playlists_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is not Playlist playlist) return;
        args.ItemContainer.ContextFlyout = PlaylistMenu(playlist);
    }

    public static MenuFlyout PlaylistMenu(Playlist playlist, Action? afterDelete = null)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(SongActions.Item("Rename…", "", () => _ = Dialogs.RenamePlaylistAsync(AppServices.Library.Current(playlist))));
        menu.Items.Add(SongActions.Item("Delete Playlist…", "", async () =>
        {
            if (await Dialogs.DeletePlaylistAsync(AppServices.Library.Current(playlist))) afterDelete?.Invoke();
        }));
        return menu;
    }
}
