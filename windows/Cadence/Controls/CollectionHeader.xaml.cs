using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cadence.Controls;

/// <summary>The top of an album, playlist or chart: artwork, title and Play and Shuffle.</summary>
public sealed partial class CollectionHeader : UserControl
{
    public CollectionHeader()
    {
        InitializeComponent();
        Show([]);
    }

    /// <summary>The songs Play and Shuffle play.</summary>
    public IReadOnlyList<Track> Tracks { get; private set; } = [];

    public string Eyebrow { set => SetText(EyebrowText, value); }

    public string Title { set => TitleText.Text = value; }

    public string? Subtitle { set => SetText(SubtitleText, value); }

    /// <summary>A subtitle that's a link, such as an album's artist.</summary>
    public string? SubtitleLinkText
    {
        set
        {
            SubtitleLink.Content = value;
            SubtitleLink.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public event Action? SubtitleLinkClicked;

    public string? Detail { set => SetText(DetailText, value); }

    public string? ArtworkUrl
    {
        set
        {
            Artwork.Source = Images.From(value);
            PlaceholderIcon.Visibility = value is null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>A Segoe Fluent Icons glyph shown when there's no artwork.</summary>
    public string PlaceholderGlyph { set => PlaceholderIcon.Glyph = value; }

    /// <summary>Square artwork for albums; wide for YouTube thumbnails.</summary>
    public bool IsArtworkWide { set => ArtworkFrame.Width = value ? 320 : 200; }

    /// <summary>More buttons after Play and Shuffle.</summary>
    public void AddButton(UIElement button) => Buttons.Children.Add(button);

    public void Show(IReadOnlyList<Track> tracks)
    {
        Tracks = tracks;
        PlayButton.IsEnabled = tracks.Count > 0;
        ShuffleButton.IsEnabled = tracks.Count > 1;
    }

    private void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        var player = AppServices.Player;
        if (player.IsShuffled) player.ToggleShuffle();
        player.Play(Tracks);
    }

    private void ShuffleButton_Click(object sender, RoutedEventArgs e)
    {
        var player = AppServices.Player;
        if (Tracks.Count == 0) return;
        // A random first song, then shuffle carries on through the rest.
        player.Play(Tracks, Random.Shared.Next(Tracks.Count));
        if (!player.IsShuffled) player.ToggleShuffle();
    }

    private void SubtitleLink_Click(object sender, RoutedEventArgs e) => SubtitleLinkClicked?.Invoke();

    private static void SetText(TextBlock block, string? text)
    {
        block.Text = text ?? "";
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
}
