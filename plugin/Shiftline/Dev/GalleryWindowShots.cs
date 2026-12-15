#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Developer tool: opens the pages of the plugin one after the other (and the tabs of the LED page) and saves a picture of
    /// the whole plugin window for each, at twice the resolution. The picture has the size the window has right now.
    /// </summary>
    internal static class GalleryWindowShots
    {
        private const double Dpi = 192;
        private const int PageDelayMilliseconds = 700;      // time for a page to load and to build its preview

        // navigation tile (x:Name in SettingsControl.xaml) -> file name
        private static readonly string[][] Pages =
        {
            new[] { "NavHome", "plugin-home" },
            new[] { "NavLed", "plugin-dash-panel" },
            new[] { "NavOverlayOverlaySettings", "plugin-overlays-general" },
            new[] { "NavOverlayStandings", "plugin-standings" },
            new[] { "NavOverlayBattleBar", "plugin-battle-bar" },
            new[] { "NavOverlayRelatives", "plugin-relatives" },
            new[] { "NavPresets", "plugin-presets" },
            new[] { "NavColours", "plugin-theme-studio" },
            new[] { "NavSettings", "plugin-settings" }
        };

        // tab header of the LED page -> file name (a tab that is not available for the chosen LED function is skipped)
        private static readonly string[][] LedTabs =
        {
            new[] { "RPM", "plugin-led-rpm" },
            new[] { "Brake", "plugin-led-brake" },
            new[] { "Pedals", "plugin-led-pedals" },
            new[] { "Effects", "plugin-led-effects" },
            new[] { "Brightness", "plugin-led-brightness" },
            new[] { "Idle", "plugin-led-idle" },
            new[] { "Fuel", "plugin-led-fuel" }
        };

        private static readonly string[] Groups = { "NavLedGroup", "NavOverlaysGroup" };

        /// <param name="start">Any element on a page of the plugin; the plugin window is found from there.</param>
        /// <returns>A line for the status text of the page.</returns>
        public static async Task<string> Run(DependencyObject start, string folder)
        {
            SettingsControl control = FindAncestor<SettingsControl>(start);
            if (control == null)
            {
                return "The plugin window was not found.";
            }

            // the groups of the navigation open, so the selected tile is visible; closed again afterwards
            Dictionary<ToggleButton, bool?> groups = new Dictionary<ToggleButton, bool?>();
            foreach (string name in Groups)
            {
                ToggleButton group = control.FindName(name) as ToggleButton;
                if (group != null)
                {
                    groups[group] = group.IsChecked;
                    group.IsChecked = true;
                }
            }

            RadioButton original = null;
            List<RadioButton> tiles = new List<RadioButton>();
            List<string> names = new List<string>();
            foreach (string[] page in Pages)
            {
                RadioButton tile = control.FindName(page[0]) as RadioButton;
                if (tile == null || !tile.IsEnabled)
                {
                    continue;
                }

                tiles.Add(tile);
                names.Add(page[1]);
                if (tile.IsChecked == true)
                {
                    original = tile;
                }
            }

            int saved = 0;
            string failure = null;
            try
            {
                for (int i = 0; i < tiles.Count; i++)
                {
                    tiles[i].IsChecked = true;
                    await Shoot(control, Path.Combine(folder, names[i] + ".png"));
                    saved++;
                }

                // the tabs of the LED page
                ContentControl host = control.FindName("PageHost") as ContentControl;
                foreach (string[] tab in LedTabs)
                {
                    control.Navigate("Led", tab[0]);
                    LedPage led = host == null ? null : host.Content as LedPage;
                    TabControl tabs = led == null ? null : led.FindName("LedTabs") as TabControl;
                    TabItem selected = tabs == null ? null : tabs.SelectedItem as TabItem;
                    if (selected == null || (string)selected.Header != tab[0])
                    {
                        continue;
                    }

                    await Shoot(control, Path.Combine(folder, tab[1] + ".png"));
                    saved++;
                }
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                PluginLog.Info("Gallery: window pictures: " + ex.Message);
            }
            finally
            {
                foreach (KeyValuePair<ToggleButton, bool?> pair in groups)
                {
                    pair.Key.IsChecked = pair.Value;
                }

                ContentControl page = control.FindName("PageHost") as ContentControl;
                LedPage ledPage = page == null ? null : page.Content as LedPage;
                if (ledPage != null)
                {
                    ledPage.SelectTab("RPM");
                }

                if (original != null)
                {
                    original.IsChecked = true;
                }
            }

            string text = "Saved " + saved + " window images to " + folder + ".";
            return failure == null ? text : text + " Stopped: " + failure;
        }

        /// <summary>Waits until the page is built, scrolls it to the top and saves the picture.</summary>
        private static async Task Shoot(SettingsControl control, string path)
        {
            ScrollViewer scroll = control.FindName("PageScroll") as ScrollViewer;
            if (scroll != null)
            {
                scroll.ScrollToTop();           // the pages share one scroll position: every picture starts at the top
            }

            await Task.Delay(PageDelayMilliseconds);
            if (scroll != null)
            {
                scroll.ScrollToTop();           // some pages scroll themselves while they load (the log on Settings)
                await Task.Delay(250);
            }

            GalleryRenderer.SavePng(Capture(control), path);
        }

        private static BitmapSource Capture(FrameworkElement control)
        {
            double width = control.ActualWidth;
            double height = control.ActualHeight;
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.DrawRectangle(new VisualBrush(control), null, new Rect(0, 0, width, height));
            }

            RenderTargetBitmap bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * Dpi / 96), (int)Math.Ceiling(height * Dpi / 96), Dpi, Dpi, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        private static T FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null)
            {
                T found = node as T;
                if (found != null)
                {
                    return found;
                }

                node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
            }

            return null;
        }
    }
}
#endif
