using Cadence.Pages;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Cadence.Helpers;

/// <summary>The first-launch welcome, as in the Kotlin apps: what Cadence is, how YouTube's
/// player works, and connecting an account.</summary>
public static class Onboarding
{
    private sealed record Step(string Glyph, string Title, string Message, string[] Points);

    private static readonly Step[] Steps =
    [
        new("", "Welcome to Cadence", "One native home for your music.",
            ["Trending music and every genre to discover", "Search songs and artists", "Synced lyrics for most songs"]),
        new("", "How Playback Works", "Cadence uses YouTube's official player, so a few of YouTube's rules apply.",
            ["Songs play in YouTube's own player", "Music videos show in Now Playing while they play", "Minimizing Cadence pauses playback"]),
        new("", "Connect Your Account", "Cadence asks Google for permission to manage your YouTube playlists. Nothing else is needed.",
            ["See and play your YouTube playlists", "Create playlists and add songs", "Disconnect any time from Settings"]),
    ];

    public static async Task ShowAsync()
    {
        for (var index = 0; index < Steps.Length; index++)
        {
            var step = Steps[index];
            var isLast = index == Steps.Length - 1;
            var dialog = new ContentDialog
            {
                Title = step.Title,
                Content = Content(step, index),
                PrimaryButtonText = isLast ? (AppServices.Account.IsConfigured && !AppServices.Account.IsSignedIn ? "Connect Account" : "Get Started") : "Continue",
                CloseButtonText = isLast ? "Not Now" : "Skip",
                DefaultButton = ContentDialogButton.Primary,
            };
            var result = await Dialogs.ShowAsync(dialog);
            if (result == ContentDialogResult.None && !isLast) break;
            if (isLast && result == ContentDialogResult.Primary && AppServices.Account.IsConfigured && !AppServices.Account.IsSignedIn)
            {
                Navigator.Navigate(typeof(SettingsPage));
            }
        }
        AppServices.Settings.HasCompletedOnboarding = true;
    }

    private static UIElement Content(Step step, int index)
    {
        var secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        var panel = new StackPanel { Spacing = 12, MinWidth = 400 };
        panel.Children.Add(new FontIcon
        {
            Glyph = step.Glyph,
            FontSize = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
            Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"],
        });
        panel.Children.Add(new TextBlock { Text = step.Message, TextWrapping = TextWrapping.Wrap });
        foreach (var point in step.Points)
        {
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                Children =
                {
                    new FontIcon { Glyph = "", FontSize = 14, Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"] },
                    new TextBlock { Text = point, TextWrapping = TextWrapping.Wrap },
                },
            });
        }
        panel.Children.Add(new TextBlock
        {
            Text = $"{index + 1} of {Steps.Length}",
            Foreground = secondary,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        });
        return panel;
    }
}
