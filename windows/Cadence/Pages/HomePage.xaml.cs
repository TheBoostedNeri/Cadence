using Cadence.Core.Models;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Cadence.Pages;

public sealed partial class HomePage : Page
{
    private IReadOnlyList<Track> _trending = [];
    private bool _hasLoaded;

    public HomePage()
    {
        InitializeComponent();
        ChartDescription.Text = AppServices.YouTube.ChartDescription;
        PlayAllButton.Visibility = Visibility.Collapsed;
        ErrorBar.IsOpen = false;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        Greeting.Text = DateTime.Now.Hour switch
        {
            < 5 => "Good evening",
            < 12 => "Good morning",
            < 18 => "Good afternoon",
            _ => "Good evening",
        };
        if (!_hasLoaded) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        _hasLoaded = true;
        ErrorBar.IsOpen = false;
        LoadingRing.Visibility = Visibility.Visible;
        try
        {
            _trending = await AppServices.YouTube.TrendingMusicAsync();
            TrendingGrid.ItemsSource = _trending;
            PlayAllButton.Visibility = _trending.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (AppError error)
        {
            _hasLoaded = false;
            ErrorBar.Title = error.Title;
            ErrorBar.Message = error.Message;
            ErrorBar.IsOpen = true;
        }
        finally
        {
            LoadingRing.Visibility = Visibility.Collapsed;
        }
    }

    private void Retry_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private void PlayAll_Click(object sender, RoutedEventArgs e) => AppServices.Player.Play(_trending, 0);

    private void Trending_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Track track) AppServices.Player.Play(_trending, _trending.ToList().IndexOf(track));
    }
}
