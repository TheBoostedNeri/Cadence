using Cadence.Core.Models;
using Cadence.Pages;
using Cadence.Services;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Cadence.Helpers;

/// <summary>The menu every song has, as in the Kotlin apps' SongViews: Play Next, Play Last, Add to
/// Playlist…, Go to Album, Go to Artist, Share and Open in YouTube.</summary>
public static class SongActions
{
    public static MenuFlyout Menu(Track track, IEnumerable<MenuFlyoutItemBase>? extras = null, bool includesQueueing = true)
    {
        var menu = new MenuFlyout();
        if (includesQueueing)
        {
            menu.Items.Add(Item("Play Next", "", () => AppServices.Player.PlayNext(track)));
            menu.Items.Add(Item("Play Last", "", () => AppServices.Player.PlayLast(track)));
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        menu.Items.Add(Item("Add to Playlist…", "", () => _ = Dialogs.AddToPlaylistAsync([track])));
        menu.Items.Add(Item("Go to Album", "", () => Navigator.Navigate(typeof(AlbumPage), track)));
        menu.Items.Add(Item("Go to Artist", "", () => Navigator.Navigate(typeof(ArtistPage), track)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Share", "", () => CopyLink(track)));
        menu.Items.Add(Item("Open in YouTube", "", () => Open(track.ExternalUrl)));
        if (extras?.ToList() is { Count: > 0 } extra)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            foreach (var item in extra) menu.Items.Add(item);
        }
        return menu;
    }

    public static MenuFlyoutItem Item(string text, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => action();
        return item;
    }

    public static void CopyLink(Track track)
    {
        var package = new DataPackage();
        package.SetText(track.ExternalUrl);
        Clipboard.SetContent(package);
        Toast.Show("Link copied");
    }

    public static void Open(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)) _ = Windows.System.Launcher.LaunchUriAsync(uri);
    }
}
