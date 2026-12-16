using Microsoft.UI.Xaml;

namespace Cadence;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    /// <summary>The app's one window, once it has launched.</summary>
    public static MainWindow? MainWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        MainWindow = new MainWindow();
        MainWindow.Activate();
    }
}
