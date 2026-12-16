using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Cadence.Controls;

/// <summary>A shelf of songs that scrolls sideways, with a header, and its own loading and error
/// states, so one shelf failing never blanks the page.</summary>
public sealed partial class TrackCarousel : UserControl
{
    private IReadOnlyList<Track> _tracks = [];
    private Action? _retry;

    public TrackCarousel()
    {
        InitializeComponent();
        ErrorBar.IsOpen = false;
    }

    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    public string Subtitle
    {
        get => SubtitleText.Text;
        set
        {
            SubtitleText.Text = value;
            SubtitleText.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public string? ActionText
    {
        get => ActionButton.Content as string;
        set
        {
            ActionButton.Content = value;
            ActionButton.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public event Action? ActionClicked;

    /// <summary>Hides the whole shelf while it has no songs, rather than an empty row.</summary>
    public bool HidesWhenEmpty { get; set; } = true;

    public void ShowLoading()
    {
        if (_tracks.Count > 0) return;
        Visibility = Visibility.Visible;
        LoadingRing.IsActive = true;
        LoadingRing.Visibility = Visibility.Visible;
        ErrorBar.IsOpen = false;
    }

    public void ShowError(AppError error, Action retry)
    {
        Visibility = Visibility.Visible;
        _retry = retry;
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        ErrorBar.Title = error.Title;
        ErrorBar.Message = error.Message;
        ErrorBar.IsOpen = true;
        List.Visibility = Visibility.Collapsed;
    }

    public void ShowTracks(IReadOnlyList<Track> tracks)
    {
        _tracks = tracks;
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        ErrorBar.IsOpen = false;
        List.ItemsSource = tracks;
        List.Visibility = Visibility.Visible;
        Visibility = tracks.Count == 0 && HidesWhenEmpty ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Show(LoadState<IReadOnlyList<Track>> state, Action retry)
    {
        switch (state)
        {
            case LoadState<IReadOnlyList<Track>>.Loaded { Value: var tracks }: ShowTracks(tracks); break;
            case LoadState<IReadOnlyList<Track>>.Failed { Error: var error }: ShowError(error, retry); break;
            case LoadState<IReadOnlyList<Track>>.Loading: ShowLoading(); break;
            default: if (_tracks.Count == 0 && HidesWhenEmpty) Visibility = Visibility.Collapsed; break;
        }
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e) => ActionClicked?.Invoke();

    private void Retry_Click(object sender, RoutedEventArgs e) => _retry?.Invoke();

    private void List_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Track track) return;
        var container = List.ContainerFromItem(track);
        var index = container is not null ? List.IndexFromContainer(container) : -1;
        if (index >= 0) AppServices.Player.Play(_tracks, index);
    }

    private void Card_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: Track track } card) return;
        args.Handled = true;
        var options = args.TryGetPosition(card, out var point) ? new FlyoutShowOptions { Position = point } : new FlyoutShowOptions();
        SongActions.Menu(track).ShowAt(card, options);
    }
}
