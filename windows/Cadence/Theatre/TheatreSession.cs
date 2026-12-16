using System.Diagnostics;
using Cadence.Core.Config;
using Cadence.Core.Downloads;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Cadence.Core.Theatre;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Cadence.Theatre;

public sealed record TheatreMenuItem(
    string Label,
    string Glyph,
    Action Action,
    bool IsDestructive = false,
    bool IsProminent = false,
    bool Enabled = true);

public abstract record TheatreMenuState(string Title, string? Subtitle, string? ArtworkUrl)
{
    public abstract int SelectableCount { get; }
    public abstract void ChooseAt(int index);

    public sealed record ActionList(
        string Title,
        string? Subtitle,
        string? ArtworkUrl,
        IReadOnlyList<TheatreMenuItem> Items,
        bool IsLoading = false) : TheatreMenuState(Title, Subtitle, ArtworkUrl)
    {
        public override int SelectableCount => Items.Count;
        public override void ChooseAt(int index)
        {
            if (index >= 0 && index < Items.Count && Items[index].Enabled) Items[index].Action();
        }
    }

    public sealed record TextPrompt(
        string Title,
        string? Subtitle,
        string Placeholder,
        string InitialText,
        string ConfirmLabel,
        int MaxLength,
        Action<string> OnConfirm,
        Action OnCancel) : TheatreMenuState(Title, Subtitle, null)
    {
        public override int SelectableCount => 0;
        public override void ChooseAt(int index) { }
    }
}

/// <summary>
/// Coordinates Theatre Mode navigation, 2D focus, keyboard/pointer routing, and overlay menus.
/// </summary>
public sealed class TheatreSession
{
    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<TheatreFocusId, Action<TheatreActionKind>> _activators = [];
    private readonly Dictionary<TheatreFocusId, (FrameworkElement Element, double CornerRadius, double Outset)> _lensElements = [];
    private UIElement? _menuOriginRoot;

    public TheatreSession(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        Router = new TheatreRouter();
        Focus = new TheatreFocusModel(new TheatreDispatcherClock(dispatcher));
    }

    public TheatreRouter Router { get; }
    public TheatreFocusModel Focus { get; }

    public StagePanel? StagePanel
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            StagePanelChanged?.Invoke();
        }
    }

    public TheatreRect? MenuOrigin { get; private set; }

    internal void SetMenuOriginRoot(UIElement root) => _menuOriginRoot = root;

    public TheatreMenuState? Menu
    {
        get;
        private set
        {
            if (value is not null && field is null && _menuOriginRoot is not null)
            {
                MenuOrigin = ResolveLensTarget(_menuOriginRoot, Focus.Focus)?.Rect;
            }
            field = value;
            Focus.IsMenuOpen = value is not null;
            MenuFocusIndex = 0;
            MenuChanged?.Invoke();
            if (value is null) MenuOrigin = null;
        }
    }

    public int MenuFocusIndex
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            MenuChanged?.Invoke();
        }
    }

    public event Action? StagePanelChanged;
    public event Action? MenuChanged;
    public event Action<TheatreFocusId, TheatreActionKind>? Activated;
    public event Action<int>? PressTriggered;
    public event Action? SearchFocusRequested;

    public int ActivationSerial { get; private set; }

    public void ClearPageActivators()
    {
        _activators.Clear();
        _lensElements.Clear();
    }

    public void RegisterLensElement(TheatreFocusId id, FrameworkElement element, double cornerRadius, double outset = 0) =>
        _lensElements[id] = (element, cornerRadius, outset);

    public void UnregisterLensElement(TheatreFocusId id, FrameworkElement element)
    {
        if (_lensElements.TryGetValue(id, out var existing) && ReferenceEquals(existing.Element, element))
        {
            _lensElements.Remove(id);
        }
    }

    public TheatreLensTarget? ResolveLensTarget(UIElement relativeTo, TheatreFocusId? id)
    {
        if (id is null || Focus.IsFocusHidden) return null;
        if (!_lensElements.TryGetValue(id, out var entry)) return null;
        var el = entry.Element;
        if (el.ActualWidth <= 0 || el.ActualHeight <= 0 || el.XamlRoot is null || relativeTo.XamlRoot is null) return null;
        try
        {
            var bounds = el.TransformToVisual(relativeTo).TransformBounds(new Windows.Foundation.Rect(0, 0, el.ActualWidth, el.ActualHeight));
            // If an item is mid-3D-turnstile rotation, keep its full unforeshortened layout width.
            var w = bounds.Width < el.ActualWidth * 0.9 ? el.ActualWidth : bounds.Width;
            var h = bounds.Height < el.ActualHeight * 0.9 ? el.ActualHeight : bounds.Height;
            var x = bounds.X - (w - bounds.Width) * 0.5;
            var y = bounds.Y - (h - bounds.Height) * 0.5;
            var rect = new TheatreRect(x, y, w, h).Inflate(entry.Outset);
            return new TheatreLensTarget(id, rect, entry.CornerRadius + entry.Outset);
        }
        catch
        {
            return null;
        }
    }

    private readonly Dictionary<TheatreFocusId, FrameworkElement> _artworkOwners = [];

    /// <summary>Gives the backdrop an item's artwork, for while it's focused.</summary>
    public void RegisterArtwork(TheatreFocusId id, FrameworkElement owner, string url)
    {
        _artworkOwners[id] = owner;
        Focus.RegisterArtwork(id, url);
    }

    /// <summary>A rebuilt page's items load before the old ones unload: only the item that
    /// registered the artwork takes it away.</summary>
    public void UnregisterArtwork(TheatreFocusId id, FrameworkElement owner)
    {
        if (!_artworkOwners.TryGetValue(id, out var existing) || !ReferenceEquals(existing, owner)) return;
        _artworkOwners.Remove(id);
        Focus.RegisterArtwork(id, null);
    }

    public void RegisterActivator(TheatreFocusId id, Action<TheatreActionKind> action) => _activators[id] = action;

    public void UnregisterActivator(TheatreFocusId id, Action<TheatreActionKind> action)
    {
        if (_activators.TryGetValue(id, out var existing) && existing == action) _activators.Remove(id);
    }

    public void Activate(TheatreActionKind kind)
    {
        if (Focus.Focus is { } id) Activate(id, kind);
    }

    public void Activate(TheatreFocusId id, TheatreActionKind kind)
    {
        if (id is TheatreFocusId.Back)
        {
            Router.GoBack();
            return;
        }
        if (id is TheatreFocusId.Settings)
        {
            Router.ShowSettings();
            return;
        }
        if (id is TheatreFocusId.Screen screen)
        {
            Router.Select(screen.Value);
            return;
        }

        ActivationSerial += 1;
        PressTriggered?.Invoke(ActivationSerial);
        Activated?.Invoke(id, kind);
        if (_activators.TryGetValue(id, out var action)) action(kind);
    }

    public bool HandleKey(Windows.System.VirtualKey key, bool isCtrl, bool isAlt, bool isShift)
    {
        Focus.KeyPressed();

        if (Menu is TheatreMenuState.TextPrompt)
        {
            if (key == Windows.System.VirtualKey.Escape)
            {
                DismissMenu();
                return true;
            }
            return false;
        }

        if (key == Windows.System.VirtualKey.Escape)
        {
            if (Menu is not null) DismissMenu();
            else if (Router.Screen == TheatreScreen.Stage && StagePanel is not null) StagePanel = null;
            else Router.GoBack();
            return true;
        }

        if (key == Windows.System.VirtualKey.Enter)
        {
            if (Menu is not null)
            {
                Menu.ChooseAt(MenuFocusIndex);
            }
            else
            {
                var kind = isAlt ? TheatreActionKind.More : isShift ? TheatreActionKind.Alternate : TheatreActionKind.Primary;
                Activate(kind);
            }
            return true;
        }

        TheatreMove? move = key switch
        {
            Windows.System.VirtualKey.Up => TheatreMove.Up,
            Windows.System.VirtualKey.Down => TheatreMove.Down,
            Windows.System.VirtualKey.Left => TheatreMove.Left,
            Windows.System.VirtualKey.Right => TheatreMove.Right,
            _ => null,
        };
        if (move is { } direction && !isCtrl && !isAlt)
        {
            if (Menu is not null)
            {
                MoveInMenu(direction);
            }
            else
            {
                switch (Focus.Move(direction, Router.Screen))
                {
                    case TheatreAdjustment.ProgressBackward:
                        AppServices.Player.Seek(Math.Max(0, AppServices.Player.CurrentTime - TheatreTokens.SeekStepSeconds));
                        break;
                    case TheatreAdjustment.ProgressForward:
                        AppServices.Player.Seek(Math.Min(AppServices.Player.Duration, AppServices.Player.CurrentTime + TheatreTokens.SeekStepSeconds));
                        break;
                    case TheatreAdjustment.VolumeDown:
                        AppServices.Player.SetVolume(AppServices.Player.Volume - TheatreTokens.VolumeStep);
                        break;
                    case TheatreAdjustment.VolumeUp:
                        AppServices.Player.SetVolume(AppServices.Player.Volume + TheatreTokens.VolumeStep);
                        break;
                }
                if (Equals(Focus.Focus, new TheatreFocusId.Action("search-field")))
                {
                    SearchFocusRequested?.Invoke();
                }
            }
            return true;
        }

        return false;
    }

    public void MoveInMenu(TheatreMove direction)
    {
        if (Menu is not { } menu || menu.SelectableCount <= 0) return;
        if (direction == TheatreMove.Up) MenuFocusIndex = Math.Max(0, MenuFocusIndex - 1);
        else if (direction == TheatreMove.Down) MenuFocusIndex = Math.Min(menu.SelectableCount - 1, MenuFocusIndex + 1);
    }

    public void DismissMenu() => Menu = null;

    // Menus

    public void ShowTrackMenu(
        Track track,
        bool hideAlbum = false,
        bool includeLyricsTiming = false,
        Action? onLyricsTimingChanged = null,
        Playlist? playlistContext = null,
        Action? onRemoveFromPlaylist = null,
        Action? onRemoveFromRecents = null)
    {
        var player = AppServices.Player;
        var likes = AppServices.Likes;
        var items = new List<TheatreMenuItem>
        {
            new("Play Next", "\uE8A9", () => { DismissMenu(); player.PlayNext(track); }),
            new("Play Last", "\uE710", () => { DismissMenu(); player.PlayLast(track); }),
            new("Add to Playlist…", "\uE8E5", () => OfferPlaylists([track])),
        };

        if (likes.CanLike(track))
        {
            var liked = likes.IsLiked(track);
            items.Add(new(liked ? "Remove Like" : "Like Song", liked ? "\uEB52" : "\uEB51", () =>
            {
                DismissMenu();
                _ = ToggleLikeAsync(track);
            }));
        }

        if (DownloadMenuItem(track) is { } downloadItem) items.Add(downloadItem);

        if (includeLyricsTiming)
        {
            items.Add(new("Show Lyrics Earlier (-0.5 s)", "\uE70E", () => AdjustLyrics(-LyricsPolicy.OffsetStep, track, onLyricsTimingChanged)));
            items.Add(new("Show Lyrics Later (+0.5 s)", "\uE70D", () => AdjustLyrics(LyricsPolicy.OffsetStep, track, onLyricsTimingChanged)));
            items.Add(new("Reset Lyrics Timing", "\uE777", () =>
            {
                AppServices.Lyrics.SetOffset(0, track);
                Toast.Show("Lyrics timing reset");
                onLyricsTimingChanged?.Invoke();
                DismissMenu();
            }));
        }

        if (!hideAlbum && track.AlbumTitle is not null)
        {
            items.Add(new("Go to Album", "\uE93C", () => { DismissMenu(); Router.Show(new TheatrePage.AlbumOf(track)); }));
        }
        if (!string.IsNullOrWhiteSpace(track.Artist))
        {
            items.Add(new("Go to Artist", "\uE77B", () => { DismissMenu(); Router.Show(new TheatrePage.ArtistOf(track)); }));
        }
        items.Add(new("Copy Link", "\uE8C8", () => { DismissMenu(); SongActions.CopyLink(track); }));
        items.Add(new("Open in YouTube", "\uE8A7", () => { DismissMenu(); SongActions.Open(track.ExternalUrl); }));

        if (onRemoveFromPlaylist is not null && playlistContext is not null)
        {
            items.Add(new("Remove from Playlist", "\uE74D", () => { DismissMenu(); onRemoveFromPlaylist(); }, IsDestructive: true));
        }
        if (onRemoveFromRecents is not null)
        {
            items.Add(new("Remove from Recently Played", "\uE74D", () => { DismissMenu(); onRemoveFromRecents(); }, IsDestructive: true));
        }

        Menu = new TheatreMenuState.ActionList(
            track.Title,
            string.IsNullOrWhiteSpace(track.Artist) ? null : track.Artist,
            track.ArtworkUrl,
            items);
    }

    private void AdjustLyrics(double delta, Track track, Action? onChanged)
    {
        AppServices.Lyrics.AdjustOffset(delta, track);
        var offset = AppServices.Lyrics.Offset(track);
        Toast.Show(offset == 0 ? "Lyrics timing reset" : $"Lyrics {Math.Abs(offset):0.0} s {(offset > 0 ? "later" : "earlier")}");
        onChanged?.Invoke();
    }

    private TheatreMenuItem? DownloadMenuItem(Track track)
    {
        var downloads = AppServices.Downloads;
        if (!downloads.CanDownload(track)) return null;
        return downloads.State(track) switch
        {
            DownloadState.Queued => new("Cancel Download", "\uE711", () => { DismissMenu(); downloads.Cancel(track); }),
            DownloadState.Downloading d => new($"Downloading… {Math.Round(d.Progress * 100)}%", "\uE896", () => { DismissMenu(); downloads.Cancel(track); }),
            DownloadState.Downloaded => new("Remove Download", "\uE74D", () => { DismissMenu(); downloads.Remove(track); }, IsDestructive: true),
            DownloadState.Failed => new("Retry Download", "\uE72C", () => { DismissMenu(); downloads.Download(track); }),
            _ => new("Download", "\uE896", () => { DismissMenu(); downloads.Download(track); }),
        };
    }

    public void ShowQueueItemMenu(QueueItem item)
    {
        var player = AppServices.Player;
        var items = new List<TheatreMenuItem>
        {
            new("Play Now", "\uE768", () => { DismissMenu(); player.SkipTo(item.Index); }),
            new("Play Next", "\uE8A9", () => { DismissMenu(); player.PlayNext(queuedAt: item.Index); }),
            new("Remove from Up Next", "\uE74D", () => { DismissMenu(); player.RemoveQueued(item.Index); }, IsDestructive: true),
        };
        Menu = new TheatreMenuState.ActionList(
            item.Track.Title,
            string.IsNullOrWhiteSpace(item.Track.Artist) ? null : item.Track.Artist,
            item.Track.ArtworkUrl,
            items);
    }

    public void ShowPlaylistMenu(Playlist playlist, Action? onDeleted = null)
    {
        var library = AppServices.Library;
        var player = AppServices.Player;
        var current = library.Current(playlist);
        var items = new List<TheatreMenuItem>
        {
            new("Play", "\uE768", () => { DismissMenu(); _ = PlayPlaylistAsync(current, shuffle: false); }),
            new("Shuffle", "\uE8B1", () => { DismissMenu(); _ = PlayPlaylistAsync(current, shuffle: true); }),
            new("Rename Playlist…", "\uE8AC", () => RenamePlaylist(current)),
            new("Delete Playlist…", "\uE74D", () =>
            {
                Confirm(
                    $"Delete “{current.Title}”?",
                    "This deletes the playlist from your YouTube account.",
                    "Delete",
                    isDestructive: true,
                    () => _ = DeletePlaylistAsync(current, onDeleted));
            }, IsDestructive: true),
        };
        Menu = new TheatreMenuState.ActionList(current.Title, Songs.Count(current.ItemCount), current.ArtworkUrl, items);
    }

    public void NewPlaylist(Action<Playlist>? onCreated = null)
    {
        Menu = new TheatreMenuState.TextPrompt(
            "New Playlist",
            "Private on your YouTube account",
            "Playlist name",
            "",
            "Create",
            YouTubeApiLimits.MaxPlaylistTitleLength,
            OnConfirm: title =>
            {
                DismissMenu();
                _ = CreatePlaylistAsync(title, onCreated);
            },
            OnCancel: DismissMenu);
    }

    public void RenamePlaylist(Playlist playlist)
    {
        Menu = new TheatreMenuState.TextPrompt(
            "Rename Playlist",
            playlist.Title,
            "Playlist name",
            playlist.Title,
            "Rename",
            YouTubeApiLimits.MaxPlaylistTitleLength,
            OnConfirm: title =>
            {
                DismissMenu();
                _ = RenamePlaylistAsync(playlist, title);
            },
            OnCancel: DismissMenu);
    }

    public void OfferPlaylists(IReadOnlyList<Track> tracks)
    {
        if (!AppServices.Account.IsSignedIn)
        {
            Notice("Connect Account", "Sign in with Google in Settings to save songs to playlists.");
            return;
        }
        _ = LoadAndShowPlaylistsForAddAsync(tracks);
    }

    public void Confirm(string title, string message, string confirmLabel, bool isDestructive, Action onConfirm)
    {
        Menu = new TheatreMenuState.ActionList(
            title,
            message,
            null,
            [
                new(confirmLabel, isDestructive ? "\uE74D" : "\uE73E", () => { DismissMenu(); onConfirm(); }, IsDestructive: isDestructive, IsProminent: !isDestructive),
                new("Cancel", "\uE711", DismissMenu),
            ]);
    }

    public void Notice(AppError error) => Notice(error.Title, error.Message);

    public void Notice(string title, string message)
    {
        Menu = new TheatreMenuState.ActionList(
            title,
            message,
            null,
            [new("OK", "\uE73E", DismissMenu, IsProminent: true)]);
    }

    private async Task ToggleLikeAsync(Track track)
    {
        try { await AppServices.Likes.ToggleAsync(track); }
        catch (Exception error) { Notice(AppError.From(error)); }
    }

    private async Task PlayPlaylistAsync(Playlist playlist, bool shuffle)
    {
        try
        {
            var entries = await AppServices.Library.EntriesAsync(playlist);
            var tracks = entries.Select(e => e.Track).ToList();
            if (tracks.Count == 0) return;
            if (shuffle && !AppServices.Player.IsShuffled) AppServices.Player.ToggleShuffle();
            AppServices.Player.Play(tracks);
        }
        catch (Exception error)
        {
            Notice(AppError.From(error));
        }
    }

    private async Task CreatePlaylistAsync(string title, Action<Playlist>? onCreated)
    {
        try
        {
            var created = await AppServices.Library.CreatePlaylistAsync(title, PlaylistPrivacy.Private);
            Toast.Show($"Created “{created.Title}”");
            onCreated?.Invoke(created);
        }
        catch (Exception error)
        {
            Notice(AppError.From(error));
        }
    }

    private async Task RenamePlaylistAsync(Playlist playlist, string title)
    {
        try
        {
            await AppServices.Library.RenameAsync(playlist, title);
            Toast.Show($"Renamed to “{title}”");
        }
        catch (Exception error)
        {
            Notice(AppError.From(error));
        }
    }

    private async Task DeletePlaylistAsync(Playlist playlist, Action? onDeleted)
    {
        try
        {
            await AppServices.Library.DeleteAsync(playlist);
            Toast.Show($"Deleted “{playlist.Title}”");
            onDeleted?.Invoke();
        }
        catch (Exception error)
        {
            Notice(AppError.From(error));
        }
    }

    private async Task LoadAndShowPlaylistsForAddAsync(IReadOnlyList<Track> tracks)
    {
        var title = tracks.Count == 1 ? $"Add “{tracks[0].Title}”" : $"Add {Songs.Count(tracks.Count)}";
        if (!AppServices.Library.Playlists.IsLoaded)
        {
            Menu = new TheatreMenuState.ActionList(title, "Choose a playlist", null, [], IsLoading: true);
            await AppServices.Library.LoadPlaylistsAsync();
        }
        if (AppServices.Library.Playlists is LoadState<IReadOnlyList<Playlist>>.Failed failed)
        {
            Notice(failed.Error);
            return;
        }
        var playlists = AppServices.Library.Playlists.ValueOrDefault ?? [];
        var items = new List<TheatreMenuItem>
        {
            new("New Playlist…", "\uE710", () => NewPlaylist(created => _ = AddTracksToPlaylistAsync(tracks, created)), IsProminent: true),
        };
        foreach (var playlist in playlists)
        {
            var target = playlist;
            items.Add(new(target.Title, "\uE90B", () => { DismissMenu(); _ = AddTracksToPlaylistAsync(tracks, target); }));
        }
        Menu = new TheatreMenuState.ActionList(title, "Choose a playlist", tracks.FirstOrDefault()?.ArtworkUrl, items);
    }

    private async Task AddTracksToPlaylistAsync(IReadOnlyList<Track> tracks, Playlist playlist)
    {
        var missing = 0;
        foreach (var track in tracks)
        {
            try { await AppServices.Library.AddAsync(track, playlist); }
            catch (AppError error) when (error.Failure == PlaybackFailure.NoYouTubeMatch) { missing++; }
            catch (Exception error) { Notice(AppError.From(error)); return; }
        }
        if (missing > 0)
        {
            Notice("Some Songs Weren't Added", $"YouTube has no video for {Songs.Count(missing)}.");
        }
        else
        {
            Toast.Show($"Added to {playlist.Title}");
        }
    }
}

/// <summary>Wires a WinUI element into <see cref="TheatreSession"/> for 2D focus, hover, clicks, and context menu.</summary>
internal static class TheatreItemWiring
{
    public static void Attach(
        FrameworkElement element,
        TheatreSession session,
        TheatreFocusId id,
        Action<TheatreActionKind> onActivate,
        Action<bool> onFocusChanged,
        string? artworkUrl = null,
        double cornerRadius = 14,
        double outset = 0,
        bool registersLens = true,
        bool autoBringIntoView = true)
    {
        if (artworkUrl is not null) session.RegisterArtwork(id, element, artworkUrl);

        // Items are built showing their unfocused look; after that only a change of this item's
        // own focus restyles it, not every move elsewhere on the page.
        var wasFocused = false;
        void UpdateFocus()
        {
            var focused = session.Focus.IsFocused(id);
            if (focused == wasFocused) return;
            wasFocused = focused;
            onFocusChanged(focused);
            if (autoBringIntoView && focused && session.Focus.FocusMovedByKeyboard)
            {
                element.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true, VerticalAlignmentRatio = 0.5, HorizontalAlignmentRatio = 0.5 });
            }
        }

        void OnPointerEntered(object sender, PointerRoutedEventArgs e) => session.Focus.PointerEntered(id);
        void OnPointerExited(object sender, PointerRoutedEventArgs e) => session.Focus.PointerExited(id);
        void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(element);
            if (point.Properties.IsRightButtonPressed)
            {
                e.Handled = true;
                session.Focus.SetFocus(id, byKeyboard: false);
                session.Activate(id, TheatreActionKind.More);
            }
        }
        void OnTapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
            session.Focus.SetFocus(id, byKeyboard: false);
            session.Activate(id, TheatreActionKind.Primary);
        }

        element.Loaded += (_, _) =>
        {
            session.RegisterActivator(id, onActivate);
            if (registersLens) session.RegisterLensElement(id, element, cornerRadius, outset);
            session.Focus.Changed += UpdateFocus;
            if (artworkUrl is not null) session.RegisterArtwork(id, element, artworkUrl);
            // A page rebuilt for new data comes back with focus where it was: show it there,
            // rather than replaying the focus animation.
            TheatreAnimations.Instantly(UpdateFocus);
        };
        element.Unloaded += (_, _) =>
        {
            session.UnregisterActivator(id, onActivate);
            if (registersLens) session.UnregisterLensElement(id, element);
            session.Focus.Changed -= UpdateFocus;
            if (artworkUrl is not null) session.UnregisterArtwork(id, element);
        };
        element.PointerEntered += OnPointerEntered;
        element.PointerExited += OnPointerExited;
        element.PointerPressed += OnPointerPressed;
        element.Tapped += OnTapped;
    }
}
