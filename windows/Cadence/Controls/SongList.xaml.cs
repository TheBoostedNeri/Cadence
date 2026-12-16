using System.ComponentModel;
using Cadence.Core.Downloads;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Cadence.Controls;

/// <summary>A list of songs: click plays the list from that song; right-click or More opens the
/// song's menu. The playing song is marked.</summary>
public sealed partial class SongList : UserControl
{
    private IReadOnlyList<Track> _tracks = [];

    public SongList()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            AppServices.Player.PropertyChanged += OnPlayerChanged;
            AppServices.Downloads.StateChanged += OnDownloadChanged;
            MarkPlaying();
        };
        Unloaded += (_, _) =>
        {
            AppServices.Player.PropertyChanged -= OnPlayerChanged;
            AppServices.Downloads.StateChanged -= OnDownloadChanged;
        };
    }

    public IReadOnlyList<Track> Tracks
    {
        get => _tracks;
        set
        {
            _tracks = value;
            List.ItemsSource = value;
        }
    }

    /// <summary>Scrolls with the songs, above them.</summary>
    public object? ListHeader
    {
        get => List.Header;
        set => List.Header = value;
    }

    public object? ListFooter
    {
        get => List.Footer;
        set => List.Footer = value;
    }

    /// <summary>Inside a page that scrolls by itself: the list shows every song and doesn't scroll.</summary>
    public bool IsNested
    {
        get;
        set
        {
            field = value;
            ScrollViewer.SetVerticalScrollMode(List, value ? ScrollMode.Disabled : ScrollMode.Enabled);
            ScrollViewer.SetVerticalScrollBarVisibility(List, value ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        }
    }

    /// <summary>Names each song's album instead of its artist, as on an artist's page.</summary>
    public bool ShowsAlbum
    {
        get;
        set
        {
            field = value;
            List.ItemTemplate = (DataTemplate)Resources[value ? "AlbumRowTemplate" : "ArtistRowTemplate"];
        }
    }

    public new Thickness Padding
    {
        get => List.Padding;
        set => List.Padding = value;
    }

    /// <summary>Items added at the end of each song's menu, such as Remove from Playlist.</summary>
    public Func<Track, IEnumerable<MenuFlyoutItemBase>>? MenuExtras { get; set; }

    /// <summary>What a click does; plays the list from the song by default.</summary>
    public Action<IReadOnlyList<Track>, int>? PlayHandler { get; set; }

    private void List_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Track track) return;
        var container = List.ContainerFromItem(track);
        var index = container is not null ? List.IndexFromContainer(container) : _tracks.ToList().IndexOf(track);
        if (index < 0) return;
        if (PlayHandler is { } play) play(_tracks, index); else AppServices.Player.Play(_tracks, index);
    }

    private MenuFlyout Menu(Track track) => SongActions.Menu(track, MenuExtras?.Invoke(track));

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Track track } button) Menu(track).ShowAt(button);
    }

    private void Row_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: Track track } row) return;
        args.Handled = true;
        var options = args.TryGetPosition(row, out var point) ? new FlyoutShowOptions { Position = point } : new FlyoutShowOptions();
        Menu(track).ShowAt(row, options);
    }

    // The playing song

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerController.CurrentTrack)) MarkPlaying();
    }

    private void OnDownloadChanged(string id)
    {
        for (var index = 0; index < List.Items.Count; index++)
        {
            if (List.Items[index] is Track track && (track.Id == id || track.AppleCatalogId == id)
                && List.ContainerFromIndex(index) is SelectorItem container)
            {
                Mark(container, track);
            }
        }
    }

    private void List_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is Track track) Mark(args.ItemContainer, track);
    }

    private void MarkPlaying()
    {
        for (var index = 0; index < List.Items.Count; index++)
        {
            if (List.ContainerFromIndex(index) is SelectorItem container && List.Items[index] is Track track) Mark(container, track);
        }
    }

    private static void Mark(DependencyObject container, Track track)
    {
        var state = AppServices.Downloads.IsEnabled ? AppServices.Downloads.State(track) : new DownloadState.None();
        if (Find<FontIcon>(container, "DownloadedIcon") is { } downloaded)
        {
            downloaded.Visibility = state is DownloadState.Downloaded ? Visibility.Visible : Visibility.Collapsed;
        }
        if (Find<ProgressRing>(container, "DownloadRing") is { } ring)
        {
            var isDownloading = state is DownloadState.Queued or DownloadState.Downloading;
            ring.Visibility = isDownloading ? Visibility.Visible : Visibility.Collapsed;
            ring.IsActive = isDownloading;
            ring.IsIndeterminate = state is not DownloadState.Downloading;
            if (state is DownloadState.Downloading downloading) ring.Value = downloading.Progress * 100;
        }
        var isPlaying = track.IsSameSong(AppServices.Player.CurrentTrack);
        if (Find<Border>(container, "PlayingIndicator") is { } indicator) indicator.Visibility = isPlaying ? Visibility.Visible : Visibility.Collapsed;
        if (Find<TextBlock>(container, "TitleText") is { } title)
        {
            if (isPlaying) title.Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"];
            else title.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    internal static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollViewer scroller) return scroller;
            if (FindScrollViewer(child) is { } found) return found;
        }
        return null;
    }

    internal static T? Find<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T element && element.Name == name) return element;
            if (Find<T>(child, name) is { } found) return found;
        }
        return null;
    }
}
