using Cadence.Services;
using Microsoft.UI.Xaml.Controls;

namespace Cadence.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        ApiKeyState.Text = AppServices.YouTube.HasApiKey ? "Set" : "Not set";
        VersionText.Text = $"Cadence {AppServices.Version}";
    }
}
