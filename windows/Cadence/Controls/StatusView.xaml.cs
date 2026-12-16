using Cadence.Core.Models;
using Cadence.Helpers;
using Cadence.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cadence.Controls;

/// <summary>A page's loading, empty or failed state, in the middle of the page.</summary>
public sealed partial class StatusView : UserControl
{
    private Action? _action;

    public StatusView()
    {
        InitializeComponent();
    }

    public void ShowLoading(string message)
    {
        Show(null, "", message, null, null);
        Ring.IsActive = true;
        Ring.Visibility = Visibility.Visible;
    }

    public void ShowMessage(string glyph, string title, string message, string? actionText = null, Action? action = null) =>
        Show(glyph, title, message, actionText, action);

    /// <summary>A failure, with Try Again, or Connect Account when an account would fix it.</summary>
    public void ShowError(AppError error, Action retry)
    {
        if (error.OffersAccountConnection)
        {
            Show("", error.Title, error.Message, "Connect Account", () => Navigator.Navigate(typeof(SettingsPage)));
        }
        else
        {
            Show("", error.Title, error.Message, error.IsRetryable ? "Try Again" : null, retry);
        }
    }

    public void Hide() => Visibility = Visibility.Collapsed;

    private void Show(string? glyph, string title, string message, string? actionText, Action? action)
    {
        Visibility = Visibility.Visible;
        Ring.IsActive = false;
        Ring.Visibility = Visibility.Collapsed;
        Icon.Visibility = glyph is null ? Visibility.Collapsed : Visibility.Visible;
        if (glyph is not null) Icon.Glyph = glyph;
        TitleText.Text = title;
        TitleText.Visibility = string.IsNullOrEmpty(title) ? Visibility.Collapsed : Visibility.Visible;
        MessageText.Text = message;
        _action = action;
        ActionButton.Content = actionText;
        ActionButton.Visibility = actionText is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e) => _action?.Invoke();
}
