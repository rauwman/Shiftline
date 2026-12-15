using System.Windows.Controls;

namespace Shiftline.Plugin
{
    /// <summary>Developer tools (Debug builds only): puts the card with the picture tools at the end of the Settings page.</summary>
    public partial class SettingsPage
    {
        partial void ExtendPage()
        {
            ((StackPanel)Content).Children.Add(new GalleryCard());
        }
    }
}
