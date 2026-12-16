using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

/// <summary>Songs played on this device, newest first.</summary>
public sealed partial class RecentsPage : Page
{
    public RecentsPage()
    {
        InitializeComponent();
        Songs.MenuExtras = track =>
        [
            SongActions.Item("Remove from Recently Played", "", () => AppServices.Recents.Remove(track)),
        ];
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        AppServices.Recents.PropertyChanged += OnRecentsChanged;
        Show();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => AppServices.Recents.PropertyChanged -= OnRecentsChanged;

    private void OnRecentsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Show();

    private void Show()
    {
        var plays = AppServices.Recents.Plays;
        Songs.Tracks = plays.Select(play => play.Track).ToList();
        ClearButton.IsEnabled = plays.Count > 0;
        if (plays.Count == 0)
        {
            Status.ShowMessage("", "Nothing Played Yet", "Songs you play show up here so you can jump back in.", "Browse Home",
                () => Navigator.Navigate(typeof(HomePage)));
        }
        else
        {
            Status.Hide();
        }
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Clear history?",
            Content = new TextBlock { Text = "This removes songs you played from this device. Your playlists aren't affected.", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "Clear History",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await Dialogs.ShowAsync(dialog) == ContentDialogResult.Primary) AppServices.Recents.Clear();
    }
}
