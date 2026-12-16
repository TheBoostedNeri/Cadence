using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Pages;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cadence.Helpers;

/// <summary>The playlist dialogs, as in the Kotlin apps' PlaylistDialogs.</summary>
public static class Dialogs
{
    /// <summary>WinUI shows one dialog at a time and throws for a second.</summary>
    private static bool _isShowing;

    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (_isShowing || Navigator.XamlRoot is not { } root) return ContentDialogResult.None;
        dialog.XamlRoot ??= root;
        dialog.RequestedTheme = (App.MainWindow?.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;
        _isShowing = true;
        try { return await dialog.ShowAsync(); }
        finally { _isShowing = false; }
    }

    private static ContentDialog Dialog(string title, object content, string primary, string close = "Cancel") => new()
    {
        Title = title,
        Content = content,
        PrimaryButtonText = primary,
        CloseButtonText = close,
        DefaultButton = ContentDialogButton.Primary,
    };

    private static TextBox NameBox(string text = "") => new()
    {
        Header = "Playlist name",
        Text = text,
        MaxLength = YouTubeApiLimits.MaxPlaylistTitleLength,
        PlaceholderText = "Playlist name",
        Description = $"Names can be up to {YouTubeApiLimits.MaxPlaylistTitleLength} characters.",
    };

    /// <summary>Asks for a name and visibility and creates the playlist. Null when cancelled or failed.</summary>
    public static async Task<Playlist?> NewPlaylistAsync()
    {
        var name = NameBox();
        var privacy = new RadioButtons { Header = "Visibility" };
        var explanation = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextWrapping = TextWrapping.Wrap,
        };
        foreach (var option in Enum.GetValues<PlaylistPrivacy>()) privacy.Items.Add(option.ToString());
        privacy.SelectionChanged += (_, _) => explanation.Text = Selected().Explanation();
        privacy.SelectedIndex = 0;
        PlaylistPrivacy Selected() => Enum.GetValues<PlaylistPrivacy>()[Math.Max(0, privacy.SelectedIndex)];

        var dialog = Dialog("New Playlist", new StackPanel { Spacing = 16, MinWidth = 360, Children = { name, privacy, explanation } }, "Create");
        dialog.IsPrimaryButtonEnabled = false;
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = name.Text.Trim().Length > 0;
        dialog.Loaded += (_, _) => name.Focus(FocusState.Programmatic);
        if (await ShowAsync(dialog) != ContentDialogResult.Primary) return null;
        try
        {
            return await AppServices.Library.CreatePlaylistAsync(name.Text.Trim(), Selected());
        }
        catch (Exception error)
        {
            await Navigator.ShowErrorAsync(AppError.From(error));
            return null;
        }
    }

    public static async Task RenamePlaylistAsync(Playlist playlist)
    {
        var name = NameBox(playlist.Title);
        var dialog = Dialog("Rename Playlist", new StackPanel { MinWidth = 360, Children = { name } }, "Rename");
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = name.Text.Trim().Length > 0 && name.Text.Trim() != playlist.Title;
        dialog.IsPrimaryButtonEnabled = false;
        dialog.Loaded += (_, _) => { name.Focus(FocusState.Programmatic); name.SelectAll(); };
        if (await ShowAsync(dialog) != ContentDialogResult.Primary) return;
        try { await AppServices.Library.RenameAsync(playlist, name.Text.Trim()); }
        catch (Exception error) { await Navigator.ShowErrorAsync(AppError.From(error)); }
    }

    /// <summary>True once the playlist is deleted.</summary>
    /// <summary>Confirms removing every downloaded song from this computer.</summary>
    public static async Task<bool> ConfirmRemoveAllDownloadsAsync()
    {
        var dialog = Dialog(
            "Remove all downloads?",
            new TextBlock { Text = "Downloaded songs are deleted from this computer. Your playlists aren't affected.", TextWrapping = TextWrapping.Wrap },
            "Remove All");
        dialog.DefaultButton = ContentDialogButton.Close;
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    public static async Task<bool> DeletePlaylistAsync(Playlist playlist)
    {
        var dialog = Dialog(
            $"Delete “{playlist.Title}”?",
            new TextBlock
            {
                Text = "This deletes the playlist from your YouTube account and can't be undone. The songs themselves aren't affected.",
                TextWrapping = TextWrapping.Wrap,
            },
            "Delete Playlist");
        dialog.DefaultButton = ContentDialogButton.Close;
        if (await ShowAsync(dialog) != ContentDialogResult.Primary) return false;
        try
        {
            await AppServices.Library.DeleteAsync(playlist);
            return true;
        }
        catch (Exception error)
        {
            await Navigator.ShowErrorAsync(AppError.From(error));
            return false;
        }
    }

    /// <summary>Picks one of the user's playlists, or a new one, and adds the songs to it.</summary>
    public static async Task AddToPlaylistAsync(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return;
        if (!AppServices.Account.IsSignedIn)
        {
            var connect = Dialog(
                "Connect to Save Songs",
                new TextBlock { Text = "Connect your YouTube account to add songs to your playlists.", TextWrapping = TextWrapping.Wrap },
                "Connect Account",
                "Not Now");
            if (await ShowAsync(connect) == ContentDialogResult.Primary) Navigator.Navigate(typeof(SettingsPage));
            return;
        }

        var library = AppServices.Library;
        Playlist? chosen = null;
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            IsItemClickEnabled = true,
            MaxHeight = 360,
            ItemTemplate = (DataTemplate)Application.Current.Resources["PlaylistRowTemplate"],
        };
        var loading = new ProgressRing { IsActive = true, Margin = new Thickness(0, 24, 0, 24) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var newPlaylist = new Button { Content = "New Playlist…" };
        var dialog = new ContentDialog
        {
            Title = tracks.Count == 1 ? "Add to Playlist" : $"Add {Songs.Count(tracks.Count)} to Playlist",
            Content = new StackPanel { Spacing = 12, MinWidth = 380, Children = { newPlaylist, loading, status, list } },
            CloseButtonText = "Cancel",
        };
        var wantsNewPlaylist = false;
        newPlaylist.Click += (_, _) => { wantsNewPlaylist = true; dialog.Hide(); };
        list.ItemClick += (_, args) => { chosen = args.ClickedItem as Playlist; dialog.Hide(); };

        void Show()
        {
            switch (library.Playlists)
            {
                case LoadState<IReadOnlyList<Playlist>>.Loaded { Value: var playlists }:
                    loading.Visibility = Visibility.Collapsed;
                    list.ItemsSource = playlists;
                    status.Visibility = playlists.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                    status.Text = "You don't have any playlists yet. Create one to add this song.";
                    newPlaylist.Content = playlists.Count == 0 ? "Create Your First Playlist" : "New Playlist…";
                    break;
                case LoadState<IReadOnlyList<Playlist>>.Failed { Error: var error }:
                    loading.Visibility = Visibility.Collapsed;
                    status.Visibility = Visibility.Visible;
                    status.Text = $"{error.Title}. {error.Message}";
                    break;
                default:
                    loading.Visibility = Visibility.Visible;
                    break;
            }
        }
        void OnLibraryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => Show();
        library.PropertyChanged += OnLibraryChanged;
        Show();
        if (!library.Playlists.IsLoaded) _ = library.LoadPlaylistsAsync();
        try { await ShowAsync(dialog); }
        finally { library.PropertyChanged -= OnLibraryChanged; }

        if (wantsNewPlaylist) chosen = await NewPlaylistAsync();
        if (chosen is null) return;
        await AddAsync(tracks, chosen);
    }

    private static async Task AddAsync(IReadOnlyList<Track> tracks, Playlist playlist)
    {
        var missing = 0;
        foreach (var track in tracks)
        {
            try
            {
                await AppServices.Library.AddAsync(track, playlist);
            }
            catch (AppError error) when (error.Failure == PlaybackFailure.NoYouTubeMatch)
            {
                missing += 1;
            }
            catch (Exception error)
            {
                await Navigator.ShowErrorAsync(AppError.From(error));
                return;
            }
        }
        if (missing > 0)
        {
            var dialog = Dialog(
                "Some Songs Weren't Added",
                new TextBlock
                {
                    Text = $"YouTube has no video for {Songs.Count(missing)}, so {(missing == 1 ? "it wasn't" : "they weren't")} added to “{playlist.Title}”.",
                    TextWrapping = TextWrapping.Wrap,
                },
                "OK",
                "");
            dialog.CloseButtonText = null;
            await ShowAsync(dialog);
        }
        else
        {
            Toast.Show($"Added to {playlist.Title}");
        }
    }
}

/// <summary>A short note at the bottom of the window that goes away by itself.</summary>
public static class Toast
{
    internal static Action<string>? Handler;

    public static void Show(string message) => Handler?.Invoke(message);
}
