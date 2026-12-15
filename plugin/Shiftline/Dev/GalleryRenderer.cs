#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Developer tool: draws an overlay from the invented sample data in its HTML page, without a window, and renders it to a PNG.
    /// The saved settings are only read, never changed: a variant overrides single choices on a copy.
    /// </summary>
    internal static class GalleryRenderer
    {
        /// <summary>Twice the layout resolution (96 dpi), for sharp pictures.</summary>
        private const double Dpi = 192;

        private const double TransparentMargin = 12;     // room for the shadows around the text
        private const double DarkMargin = 24;

        private static readonly FieldInfo StandingsValues = typeof(StandingsOptions).GetField("_values", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo BattleBarValues = typeof(BattleBarOptions).GetField("_values", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo TrackMapValues = typeof(TrackMapOptions).GetField("_values", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>A picture of an overlay and its size in layout units (96 dpi).</summary>
        internal sealed class Picture
        {
            public BitmapSource Image;
            public Size Size;

            /// <summary>The page and the messages played into it, so the same picture can be replayed in a normal browser
            /// (Dev/overlay-replay.js).</summary>
            public string Page;
            public IList<string> Messages;
        }

        /// <summary>
        /// Draws the overlay of a variant with the invented sample data in its HTML page, off screen, and returns the picture.
        /// The HTML views are the same as in the overlay windows; the WPF overlay classes are not used any more.
        /// Call on the UI thread.
        /// </summary>
        public static async Task<Picture> CaptureAsync(GalleryVariant variant)
        {
            HtmlCapture.Recorder recorder = new HtmlCapture.Recorder();
            StandingsSnapshot sample = StandingsSample.Create(variant.Race);
            string page;
            Size size;

            if (variant.Overlay == OverlayData.BattleBarKey)
            {
                BattleBarOptions options = BattleBarOptions.Load().ForFeatures(StandingsFeatures.All);
                Dictionary<string, string> values = Overridden(BattleBarValues, options, variant);
                values["H.Clock"] = "0";             // the bar shows the real time of this PC
                BattleBarValues.SetValue(options, values);
                if (options.Get("Sort") == "Track")
                {
                    sample = StandingsSample.OnTrack(sample);
                }

                BattleBarHtmlView bar = new BattleBarHtmlView();
                bar.ApplyOptions(options);
                bar.Attach(recorder);
                bar.Update(sample.As(StandingsFeatures.All, "IRacing"));
                page = BattleBarHtmlView.Page;
                size = bar.DesignSize;
            }
            else if (variant.Overlay == OverlayData.TrackMapKey)
            {
                TrackMapOptions options = TrackMapOptions.Load();
                TrackMapValues.SetValue(options, Overridden(TrackMapValues, options, variant));
                TrackMapHtmlView map = new TrackMapHtmlView();
                map.ApplyOptions(options);
                map.Attach(recorder);
                map.Update(TrackMapSample.Create(0).As(StandingsFeatures.All, "IRacing"));
                page = TrackMapHtmlView.Page;
                size = map.DesignSize;              // after the update: the track shape decides the size
            }
            else
            {
                StandingsOptions standings = StandingsOptions.Load(variant.Overlay).ForFeatures(StandingsFeatures.All);
                Dictionary<string, string> choices = Overridden(StandingsValues, standings, variant);
                ReplaceClock(choices);
                StandingsValues.SetValue(standings, choices);
                if (!variant.HeaderOn)
                {
                    PrivateSet(typeof(StandingsOptions), standings, "Header", false);
                }

                if (variant.Overlay == OverlayData.RelativesKey)
                {
                    sample = StandingsSample.OnTrack(sample);
                }

                StandingsSnapshot shown = sample.As(StandingsFeatures.All, "IRacing");
                StandingsHtmlView view = new StandingsHtmlView(variant.Overlay) { InRace = shown.IsRace };
                view.ApplyOptions(standings);
                view.Attach(recorder);
                view.Update(shown);
                page = StandingsHtmlView.Page;
                size = view.DesignSize;
            }

            BitmapSource image = await HtmlCapture.RenderAsync(page, size, recorder.Messages, Dpi / 96);
            return new Picture { Image = image, Size = size, Page = page, Messages = recorder.Messages };
        }

        /// <summary>Puts a captured overlay on a see-through or a dark background, at twice the resolution.</summary>
        public static BitmapSource Render(Picture picture, bool dark)
        {
            Image overlay = new Image { Source = picture.Image, Width = picture.Size.Width, Height = picture.Size.Height, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(overlay, BitmapScalingMode.HighQuality);
            double margin = dark ? DarkMargin : TransparentMargin;
            Border frame = new Border { Padding = new Thickness(margin), Child = overlay };
            if (dark)
            {
                LinearGradientBrush gradient = new LinearGradientBrush(Color.FromRgb(0x1A, 0x20, 0x29), Color.FromRgb(0x0B, 0x0E, 0x13), 45);
                gradient.Freeze();
                frame.Background = gradient;
            }

            frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size size = frame.DesiredSize;
            frame.Arrange(new Rect(0, 0, size.Width, size.Height));
            frame.UpdateLayout();

            int width = (int)Math.Ceiling(size.Width * Dpi / 96);
            int height = (int)Math.Ceiling(size.Height * Dpi / 96);
            RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, Dpi, Dpi, PixelFormats.Pbgra32);
            bitmap.Render(frame);
            bitmap.Freeze();
            frame.Child = null;
            return bitmap;
        }

        public static void SavePng(BitmapSource image, string path)
        {
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (FileStream stream = File.Create(path))
            {
                encoder.Save(stream);
            }
        }

        /// <summary>A copy of the option values of an options object with the choices of the variant on top.</summary>
        private static Dictionary<string, string> Overridden(FieldInfo field, object options, GalleryVariant variant)
        {
            if (field == null)
            {
                throw new InvalidOperationException("The private field _values of the options class was renamed. Update GalleryRenderer.");
            }

            Dictionary<string, string> saved = (Dictionary<string, string>)field.GetValue(options);
            Dictionary<string, string> values = new Dictionary<string, string>(saved, StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in variant.Choices)
            {
                values[pair.Key] = pair.Value;
            }

            return values;
        }

        /// <summary>
        /// "Clock" is the real time of this PC, which does not belong into a picture. It is replaced by the first of a few
        /// other header items that is not shown yet (so the same value never appears twice), or by nothing.
        /// </summary>
        private static void ReplaceClock(Dictionary<string, string> choices)
        {
            string[] slots = { "H.Left", "H.C1", "H.C2", "H.C3", "H.Right" };
            string[] spare = { "Sim", "Session", "Track", "Car", "Inc" };
            foreach (string slot in slots)
            {
                string value;
                if (!choices.TryGetValue(slot, out value) || value != "Clock")
                {
                    continue;
                }

                string replacement = "Off";
                foreach (string candidate in spare)
                {
                    bool used = false;
                    foreach (string other in slots)
                    {
                        string shown;
                        if (choices.TryGetValue(other, out shown) && shown == candidate)
                        {
                            used = true;
                        }
                    }

                    if (!used)
                    {
                        replacement = candidate;
                        break;
                    }
                }

                choices[slot] = replacement;
            }
        }

        /// <summary>Sets a property that only has a private setter.</summary>
        private static void PrivateSet(Type type, object target, string name, object value)
        {
            PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo setter = property == null ? null : property.GetSetMethod(true);
            if (setter == null)
            {
                throw new InvalidOperationException("The property " + name + " of " + type.Name + " has no setter any more. Update GalleryRenderer.");
            }

            setter.Invoke(target, new[] { value });
        }
    }
}
#endif
