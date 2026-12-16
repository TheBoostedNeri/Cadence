using Cadence.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cadence.Helpers;

/// <summary>Moves between pages from anywhere: song menus, Now Playing and shelves.</summary>
public static class Navigator
{
    /// <summary>Set by the main window.</summary>
    internal static Action<Type, object?>? NavigateHandler;
    internal static Action? CloseNowPlayingHandler;

    public static void Navigate(Type page, object? parameter = null)
    {
        CloseNowPlayingHandler?.Invoke();
        NavigateHandler?.Invoke(page, parameter);
    }

    public static XamlRoot? XamlRoot => App.MainWindow?.Content.XamlRoot;

    /// <summary>Shows an error the user should read, with an OK button.</summary>
    public static async Task ShowErrorAsync(AppError error)
    {
        if (XamlRoot is not { } root) return;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = error.Title,
            Content = new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "OK",
            DefaultButton = ContentDialogButton.Close,
        };
        await Dialogs.ShowAsync(dialog);
    }
}
