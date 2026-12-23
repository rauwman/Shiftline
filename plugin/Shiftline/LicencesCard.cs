using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace Shiftline.Plugin
{
    /// <summary>
    /// The Licences tile at the bottom of the Home page: Shiftline's own licence, the sources of the track shapes and, track by
    /// track, the drawings by others that a layout was traced from (author, source, licence). The credit lines of the Track Map
    /// page link here. Built in code from the loaded track data, so new credited layouts show up without a change here.
    /// </summary>
    internal sealed class LicencesCard : Border
    {
        private readonly StackPanel _body = new StackPanel();
        private readonly Dictionary<string, FrameworkElement> _rows = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);
        private DispatcherTimer _wait;

        public LicencesCard()
        {
            SetResourceReference(StyleProperty, "GlassCard");
            Child = _body;
            Loaded += (sender, args) =>
            {
                Rebuild();
                if (!TrackLibrary.IsReady && _wait == null)
                {
                    _wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                    _wait.Tick += (s, a) =>
                    {
                        if (TrackLibrary.IsReady)
                        {
                            _wait.Stop();
                            _wait = null;
                            Rebuild();
                        }
                    };
                    _wait.Start();
                }
            };
            Unloaded += (sender, args) =>
            {
                if (_wait != null)
                {
                    _wait.Stop();
                    _wait = null;
                }
            };
        }

        /// <summary>The licence page of a licence as its short name gives it ("CC BY-SA 3.0", "ODbL 1.0"); null when it is not known.</summary>
        internal static string LicenceUrl(string name)
        {
            string text = (name ?? string.Empty).Trim();
            Match cc = Regex.Match(text, @"^CC[ -]BY(-SA)?(?:[ -](\d\.\d))?", RegexOptions.IgnoreCase);
            if (cc.Success)
            {
                string kind = cc.Groups[1].Success ? "by-sa" : "by";
                return "https://creativecommons.org/licenses/" + kind + "/" + (cc.Groups[2].Success ? cc.Groups[2].Value + "/" : string.Empty);
            }

            if (Regex.IsMatch(text, @"^CC0", RegexOptions.IgnoreCase))
            {
                return "https://creativecommons.org/publicdomain/zero/1.0/";
            }

            if (Regex.IsMatch(text, @"^ODbL", RegexOptions.IgnoreCase))
            {
                return "https://opendatacommons.org/licenses/odbl/1.0/";
            }

            return null;
        }

        /// <summary>Scrolls to the tile, or to the entry of one track.</summary>
        public void Reveal(string layoutId)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                FrameworkElement row;
                if (layoutId != null && _rows.TryGetValue(layoutId, out row))
                {
                    row.BringIntoView();
                }
                else
                {
                    BringIntoView(new Rect(0, 0, Math.Max(1, ActualWidth), Math.Min(Math.Max(1, ActualHeight), 120)));
                }
            }), DispatcherPriority.ContextIdle);
        }

        private void Rebuild()
        {
            _body.Children.Clear();
            _rows.Clear();
            IconTitle title = new IconTitle { IconKey = "Log", Text = "Licences and credits" };
            _body.Children.Add(title);

            _body.Children.Add(Hint("Shiftline is free software. The track shapes use the data and drawings below.", 10));

            _body.Children.Add(Label("SHIFTLINE", 16));
            TextBlock own = Hint("GNU General Public License v3 or later, with an additional permission for SimHub. ", 4);
            own.Inlines.Add(Link("Licence text", "https://github.com/rauwman/Shiftline/blob/main/LICENSE.txt"));
            own.Inlines.Add(new Run(", "));
            own.Inlines.Add(Link("Additional permission and third-party parts", "https://github.com/rauwman/Shiftline/blob/main/NOTICE.txt"));
            _body.Children.Add(own);

            _body.Children.Add(Label("TRACK SHAPES", 16));
            TextBlock osm = Hint("© OpenStreetMap contributors, Open Database Licence (ODbL 1.0). ", 4);
            osm.Inlines.Add(Link("openstreetmap.org/copyright", "https://www.openstreetmap.org/copyright"));
            _body.Children.Add(osm);
            TextBlock sra = Hint("SIMRacingApps, Apache License 2.0. ", 4);
            sra.Inlines.Add(Link("Source", "https://github.com/SIMRacingApps/SIMRacingAppsServer"));
            _body.Children.Add(sra);

            _body.Children.Add(Label("DRAWINGS BY OTHERS", 16));
            if (!TrackLibrary.IsReady)
            {
                _body.Children.Add(Hint("Loading the track shapes ...", 4));
            }
            else
            {
                TrackLayout[] credited = TrackLibrary.Layouts.Where(l => l.HasCredit).OrderBy(l => l.Title, StringComparer.OrdinalIgnoreCase).ToArray();
                if (credited.Length == 0)
                {
                    _body.Children.Add(Hint("No track line is based on a drawing by someone else.", 4));
                }
                else
                {
                    _body.Children.Add(Hint("The line of these tracks was traced from a drawing by someone else and adapted. Each stays under the licence of its drawing.", 4));
                    foreach (TrackLayout layout in credited)
                    {
                        TextBlock row = Hint(layout.Title + ": " + (layout.CreditAuthor.Length > 0 ? layout.CreditAuthor + ", " : string.Empty), 8);
                        string url = LicenceUrl(layout.CreditLicense);
                        row.Inlines.Add(url == null ? (Inline)new Run(layout.CreditLicense) : Link(layout.CreditLicense, url));
                        if (layout.CreditUrl.Length > 0)
                        {
                            row.Inlines.Add(new Run(", "));
                            row.Inlines.Add(Link("Source", layout.CreditUrl));
                        }

                        row.Inlines.Add(new Run(", adapted"));
                        _body.Children.Add(row);
                        _rows[layout.Id] = row;
                    }
                }
            }

            _body.Children.Add(Hint("The full licence texts come with the track file (folder LICENSES in Shiftline.Tracks.zip).", 16));
        }

        private static TextBlock Hint(string text, double top)
        {
            TextBlock block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            block.SetResourceReference(StyleProperty, "CardHint");
            return block;
        }

        private static TextBlock Label(string text, double top)
        {
            TextBlock block = new TextBlock { Text = text, Margin = new Thickness(0, top, 0, 2) };
            block.SetResourceReference(StyleProperty, "FieldLabel");
            return block;
        }

        private static Hyperlink Link(string text, string url)
        {
            Hyperlink link = new Hyperlink(new Run(text));
            Uri uri;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                link.NavigateUri = uri;
                link.RequestNavigate += (sender, args) =>
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(args.Uri.AbsoluteUri) { UseShellExecute = true });
                    }
                    catch (Exception ex)
                    {
                        PluginLog.Info("Could not open " + args.Uri + ": " + ex.Message);
                    }

                    args.Handled = true;
                };
            }

            return link;
        }
    }
}
