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
        // A new account gets its own name; the next visit to Home fetches it.
        AppServices.Account.SignedInChanged += () => DispatcherQueue.TryEnqueue(() =>
        {
            _firstName = null;
            _isFirstNameLoaded = false;
            ShowGreeting();
        });
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ShowGreeting();
        _ = LoadFirstNameAsync();
        if (!_hasLoaded) _ = LoadAsync();
    }

    /// <summary>The connected account's first name, for the greeting; fetched once per account.</summary>
    private string? _firstName;
    private bool _isFirstNameLoaded;

    private void ShowGreeting()
    {
        var greeting = DateTime.Now.Hour switch
        {
            < 5 => "Good evening",
            < 12 => "Good morning",
            < 18 => "Good afternoon",
            _ => "Good evening",
        };
        Greeting.Text = _firstName is null ? greeting : $"{greeting}, {_firstName}";
    }

    private async Task LoadFirstNameAsync()
    {
        if (!AppServices.Account.IsSignedIn)
        {
            _firstName = null;
            _isFirstNameLoaded = false;
            ShowGreeting();
            return;
        }
        if (_isFirstNameLoaded) return;
        _isFirstNameLoaded = true;
        var firstName = await AppServices.YouTube.ProfileFirstNameAsync();
        // Disconnected meanwhile: the name belongs to the old account.
        if (!_isFirstNameLoaded || !AppServices.Account.IsSignedIn) return;
        _firstName = firstName;
        ShowGreeting();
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
