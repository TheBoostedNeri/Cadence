using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Cadence.Helpers;

/// <summary>Helpers for x:Bind, which doesn't turn strings into images by itself.</summary>
public static class Images
{
    public static ImageSource? From(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? new BitmapImage(uri) : null;

    /// <summary>Artwork decoded at the size it's shown, so long lists stay light.</summary>
    public static ImageSource? Thumbnail(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? new BitmapImage(uri) { DecodePixelWidth = 160, DecodePixelType = DecodePixelType.Logical }
            : null;
}
