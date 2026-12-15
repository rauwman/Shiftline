using System;
using System.Windows;
using System.Windows.Controls;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Developer tool, debug builds only (Directory.Build.targets builds the Dev folder in Debug and in no other
    /// configuration): the card at the end of the Settings page with the buttons that save the pictures for the README.
    /// </summary>
    public partial class GalleryCard : UserControl
    {
        public GalleryCard()
        {
            InitializeComponent();
        }

        private async void SaveOverlays_Click(object sender, RoutedEventArgs e)
        {
            SetBusy(true);
            try
            {
                StatusText.Text = await GalleryExporter.Run(TransparentToggle.IsChecked == true, DarkToggle.IsChecked == true);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Failed: " + ex.Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>Opens every page of the plugin in turn and saves a picture of the window. This card is hidden meanwhile.</summary>
        private async void SaveWindow_Click(object sender, RoutedEventArgs e)
        {
            string folder = GalleryExporter.ChooseFolder();
            if (folder == null)
            {
                StatusText.Text = "Cancelled.";
                return;
            }

            SetBusy(true);
            Visibility = Visibility.Collapsed;
            try
            {
                StatusText.Text = await GalleryWindowShots.Run(this, folder);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Failed: " + ex.Message;
            }
            finally
            {
                Visibility = Visibility.Visible;
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            OverlaysButton.IsEnabled = !busy;
            WindowButton.IsEnabled = !busy;
        }
    }
}
