using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Cadence.Helpers;

/// <summary>Helpers for x:Bind, which doesn't turn strings into images by itself.</summary>
public static class Images
{
    public static ImageSource? From(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? new BitmapImage(uri) : null;

    /// <summary>Artwork decoded at the size it's shown, so long lists stay light.</summary>
    public static ImageSource? Thumbnail(string? url) => Sized(url, 96);

    /// <summary>Card-sized artwork.</summary>
    public static ImageSource? Medium(string? url) => Sized(url, 336);

    private static ImageSource? Sized(string? url, int pixels) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? new BitmapImage(uri) { DecodePixelWidth = pixels, DecodePixelType = DecodePixelType.Logical }
            : null;

    public static string YearText(int? year) => year?.ToString() ?? "";

    public static Visibility VisibleWhen(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility VisibleWhenText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
}
