using Cadence.Core.Auth;
using Cadence.Core.Models;
using Cadence.Core.Updates;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Cadence.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly GoogleAccount _account = AppServices.Account;
    private CancellationTokenSource? _signIn;
    private int _profileLoad;

    public SettingsPage()
    {
        InitializeComponent();
        ApiKeyState.Text = AppServices.YouTube.HasApiKey ? "Set" : "Not set";
        VersionText.Text = $"Cadence {AppServices.Version}";
        Loaded += (_, _) =>
        {
            AppServices.Updates.PropertyChanged += OnUpdatesChanged;
            ShowUpdates();
        };
        Unloaded += (_, _) => AppServices.Updates.PropertyChanged -= OnUpdatesChanged;
        AccountErrorBar.IsOpen = false;
        var settings = AppServices.Settings;
        AutoplaySwitch.IsOn = AppServices.Player.IsAutoplayEnabled;
        WordSweepSwitch.IsOn = settings.IsWordSweepEnabled;
        BackgroundPlaySwitch.IsOn = settings.IsBackgroundPlayEnabled;
        DownloadsSwitch.IsOn = settings.IsDownloadsEnabled;
        ShowDownloads();
        if (!_account.IsConfigured)
        {
            SignInButton.IsEnabled = false;
            SignInHint.Text = $"Add {GoogleAccount.ClientIdSetting} to Config/Secrets.xcconfig, then build the app again, to enable this.";
        }
        Loaded += (_, _) =>
        {
            _account.SignedInChanged += OnSignedInChanged;
            ShowAccount();
        };
        Unloaded += (_, _) => _account.SignedInChanged -= OnSignedInChanged;
    }

    private void AutoplaySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (AutoplaySwitch.IsOn != AppServices.Player.IsAutoplayEnabled) AppServices.Player.ToggleAutoplay();
    }

    private void WordSweepSwitch_Toggled(object sender, RoutedEventArgs e) => AppServices.Settings.IsWordSweepEnabled = WordSweepSwitch.IsOn;

    private void BackgroundPlaySwitch_Toggled(object sender, RoutedEventArgs e) => AppServices.Settings.IsBackgroundPlayEnabled = BackgroundPlaySwitch.IsOn;

    private void DownloadsSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.IsDownloadsEnabled = DownloadsSwitch.IsOn;
        ShowDownloads();
    }

    private void ShowDownloads()
    {
        var downloads = AppServices.Downloads;
        DownloadDetails.Visibility = downloads.IsEnabled && downloads.Songs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DownloadCountText.Text = downloads.Songs.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        DownloadSizeText.Text = Cadence.Core.Text.FileSize.Format(downloads.TotalBytes);
    }

    private void DownloadedSongs_Click(object sender, RoutedEventArgs e) => Navigator.Navigate(typeof(DownloadsPage));

    private async void RemoveAllDownloads_Click(object sender, RoutedEventArgs e)
    {
        if (!await Dialogs.ConfirmRemoveAllDownloadsAsync()) return;
        AppServices.Downloads.RemoveAll();
        ShowDownloads();
    }

    private void OnUpdatesChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => DispatcherQueue.TryEnqueue(ShowUpdates);

    private void ShowUpdates()
    {
        var state = AppServices.Updates.State;
        UpdateText.Text = state switch
        {
            UpdateState.Checking => "Checking for updates…",
            UpdateState.UpToDate => "Up to date",
            UpdateState.Available available => $"Version {available.Version} is available",
            UpdateState.Downloading downloading => $"Downloading {downloading.Version}…" + (downloading.Fraction is { } fraction ? $" {(int)(fraction * 100)}%" : ""),
            UpdateState.Installing installing => $"Closing to install {installing.Version}…",
            UpdateState.Failed failed => failed.Message,
            _ => "",
        };
        UpdateText.Visibility = UpdateText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var action = state switch
        {
            UpdateState.Idle or UpdateState.UpToDate or UpdateState.Failed => "Check Now",
            UpdateState.Available { CanInstall: true } => "Install and Restart",
            UpdateState.Available => "Download",
            _ => null,
        };
        UpdateButton.Content = action;
        UpdateButton.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateRing.IsActive = action is null;
        UpdateRing.Visibility = action is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        var updates = AppServices.Updates;
        _ = updates.State is UpdateState.Available ? updates.InstallAsync() : updates.CheckAsync();
    }

    private void ShowOnboarding_Click(object sender, RoutedEventArgs e) => _ = Onboarding.ShowAsync();

    // The account can change off the UI thread, when a refresh finds it was revoked.
    private void OnSignedInChanged() => DispatcherQueue.TryEnqueue(ShowAccount);

    private void ShowAccount()
    {
        var isSignedIn = _account.IsSignedIn;
        SignedInPanel.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        SignedOutPanel.Visibility = isSignedIn ? Visibility.Collapsed : Visibility.Visible;
        if (isSignedIn) _ = LoadProfileAsync();
    }

    private async Task LoadProfileAsync()
    {
        var load = ++_profileLoad;
        AccountName.Text = "Loading account…";
        AccountState.Text = "Connected";
        AccountState.Foreground = (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"];
        AccountPicture.ProfilePicture = null;
        AccountPicture.DisplayName = "";
        try
        {
            var channel = await AppServices.YouTube.MyChannelAsync();
            if (load != _profileLoad) return;
            AccountName.Text = channel?.Title is { Length: > 0 } title ? title : "YouTube Account";
            AccountPicture.DisplayName = channel?.Title ?? "";
            AccountPicture.ProfilePicture = Images.From(channel?.AvatarUrl);
        }
        catch (AppError error)
        {
            if (load != _profileLoad || !_account.IsSignedIn) return;
            AccountName.Text = error.Title;
            AccountState.Text = error.Message;
            AccountState.Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"];
        }
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        AccountErrorBar.IsOpen = false;
        var signIn = _signIn = new CancellationTokenSource();
        SetSigningIn(true);
        try
        {
            await _account.SignInAsync(url => Windows.System.Launcher.LaunchUriAsync(url).AsTask(), signIn.Token);
            // The browser has the focus now; bring Cadence back.
            App.MainWindow?.Activate();
        }
        catch (AppError error) when (error.Kind != AppErrorKind.SignInCancelled)
        {
            AccountErrorBar.Title = error.Title;
            AccountErrorBar.Message = error.Message;
            AccountErrorBar.IsOpen = true;
        }
        catch (AppError)
        {
            // Cancelled: nothing to say.
        }
        finally
        {
            _signIn = null;
            signIn.Dispose();
            SetSigningIn(false);
        }
    }

    private void CancelSignIn_Click(object sender, RoutedEventArgs e) => _signIn?.Cancel();

    private void SetSigningIn(bool isSigningIn)
    {
        SignInButton.Visibility = isSigningIn ? Visibility.Collapsed : Visibility.Visible;
        CancelSignInButton.Visibility = isSigningIn ? Visibility.Visible : Visibility.Collapsed;
        SignInProgress.IsActive = isSigningIn;
        SignInHint.Text = isSigningIn
            ? "Finish signing in with Google in your browser."
            : "Sign in with Google in your browser to use your playlists.";
    }

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Disconnect your YouTube account?",
            Content = "Your playlists stay on YouTube.",
            PrimaryButtonText = "Disconnect",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _profileLoad += 1;
        await _account.SignOutAsync();
    }
}
