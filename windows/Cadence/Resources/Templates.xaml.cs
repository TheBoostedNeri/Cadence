using Microsoft.UI.Xaml;

namespace Cadence.Resources;

/// <summary>Shared item templates. A class of its own so the templates can use x:Bind.</summary>
public sealed partial class Templates : ResourceDictionary
{
    public Templates()
    {
        InitializeComponent();
    }
}
