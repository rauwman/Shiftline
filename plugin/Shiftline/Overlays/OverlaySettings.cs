using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Shiftline.Plugin
{
    /// <summary>Where an overlay sits: the screen (see OverlayScreens), and position and size as parts (0..1) of that screen.</summary>
    public sealed class OverlayPlacement
    {
        public string Screen { get; set; }
        public string ScreenId { get; set; }
        public bool MainScreen { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }

        public OverlayPlacement Copy()
        {
            return new OverlayPlacement { Screen = Screen, ScreenId = ScreenId, MainScreen = MainScreen, X = X, Y = Y, W = W, H = H };
        }
    }

    /// <summary>
    /// General overlay settings, kept in their own small file (Overlays.json next to the other plugin data).
    /// The update rate (one value for all overlays), which overlays are switched on,
    /// and where each overlay sits. Later the switches and positions move into the presets.
    /// </summary>
    public static class OverlaySettings
    {
        public static readonly int[] Rates = { 5, 10, 15, 20, 30 };
        public const int DefaultRate = 10;

        /// <summary>The choices of the overlay frame rate: most frames per second the overlays draw (0 = unlimited).</summary>
        public static readonly int[] FrameRates = { 30, 60, 90, 120, 0 };
        public const int DefaultFrameRate = 60;

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, OverlayPlacement> Placements = new Dictionary<string, OverlayPlacement>();
        // the layouts (places and sizes) of the other monitor setups; the one in use is in Placements and Options
        private static readonly Dictionary<string, JObject> Layouts = new Dictionary<string, JObject>();
        private static string _setup;
        private static readonly HashSet<string> EnabledOverlays = new HashSet<string>();
        private static readonly Dictionary<string, Dictionary<string, string>> Options = new Dictionary<string, Dictionary<string, string>>();
        private static int _globalRate = DefaultRate;
        private static bool _onlyWhenGameInFront = true;
        private static bool _showInReplays;
        private static bool _showInGarage;
        private static int _frameRate = DefaultFrameRate;
        private static bool _gpuRealtime;
        private static int _alignMargin = 5;

        /// <summary>The largest distance for the align buttons of edit mode, in pixels (chosen in steps of 5).</summary>
        public const int MaxAlignMargin = 50;
        private static readonly Dictionary<string, int> GameFeatures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>How often the overlays draw at most, per second (0 = as often as the screen allows). Default 60.</summary>
        public static int FrameRate
        {
            get { lock (Gate) { return _frameRate; } }
            set
            {
                lock (Gate)
                {
                    _frameRate = Array.IndexOf(FrameRates, value) >= 0 ? value : DefaultFrameRate;
                }

                Save();
                RaiseChanged();
            }
        }

        /// <summary>GPU priority realtime for the overlays (SimHub and the browser of the HTML overlays). Default off (normal).</summary>
        public static bool GpuRealtime
        {
            get { lock (Gate) { return _gpuRealtime; } }
            set
            {
                lock (Gate)
                {
                    _gpuRealtime = value;
                }

                Save();
                RaiseChanged();
            }
        }

        /// <summary>Overlays show only while the game window is in front (edit mode shows them anyway). Default on.</summary>
        public static bool OnlyWhenGameInFront
        {
            get { lock (Gate) { return _onlyWhenGameInFront; } }
            set
            {
                lock (Gate)
                {
                    _onlyWhenGameInFront = value;
                }

                Save();
                RaiseChanged();
            }
        }

        /// <summary>Overlays also show while a replay plays (edit mode shows them anyway). Default off.</summary>
        public static bool ShowInReplays
        {
            get { lock (Gate) { return _showInReplays; } }
            set
            {
                lock (Gate)
                {
                    _showInReplays = value;
                }

                Save();
                RaiseChanged();
            }
        }

        /// <summary>Overlays also show in the garage and the game's menus (edit mode shows them anyway). Default off.</summary>
        public static bool ShowInGarage
        {
            get { lock (Gate) { return _showInGarage; } }
            set
            {
                lock (Gate)
                {
                    _showInGarage = value;
                }

                Save();
                RaiseChanged();
            }
        }

        /// <summary>
        /// Remembers which data a game delivered (as StandingsFeatures), so the preview can show that game's columns while
        /// it is not running. Saved only when it changed. Any thread.
        /// </summary>
        public static void RememberFeatures(string game, int features)
        {
            if (string.IsNullOrEmpty(game))
            {
                return;
            }

            lock (Gate)
            {
                int known;
                if (GameFeatures.TryGetValue(game, out known) && known == features)
                {
                    return;
                }

                GameFeatures[game] = features;
            }

            Save();
        }

        /// <summary>What the game delivered the last time it ran, or null if it never ran with Shiftline.</summary>
        public static int? KnownFeatures(string game)
        {
            lock (Gate)
            {
                int known;
                return game != null && GameFeatures.TryGetValue(game, out known) ? known : (int?)null;
            }
        }

        /// <summary>Distance to the screen edge when an overlay is aligned in edit mode (left, right, top, bottom). Default 5.</summary>
        public static int AlignMargin
        {
            get { lock (Gate) { return _alignMargin; } }
            set
            {
                lock (Gate)
                {
                    _alignMargin = Math.Max(0, Math.Min(MaxAlignMargin, value));
                }

                Save();
            }
        }

        /// <summary>Raised after a switch, a rate or the positions changed (not when one overlay was moved). Any thread.</summary>
        public static event Action Changed;

        static OverlaySettings()
        {
            Load();
        }

        private static string FilePath
        {
            get { return Path.Combine(ProfileStore.RootFolder, "Overlays.json"); }
        }

        /// <summary>How often the overlays read and redraw their data, per second (one value for all overlays).</summary>
        public static int GlobalRate
        {
            get { lock (Gate) { return _globalRate; } }
            set
            {
                lock (Gate)
                {
                    _globalRate = Snap(value);
                }

                Save();
                RaiseChanged();
            }
        }

        /// <summary>A design option of one overlay (for example its columns), or the fallback when it was never set.</summary>
        public static string GetOption(string overlay, string name, string fallback)
        {
            lock (Gate)
            {
                Dictionary<string, string> own;
                string value;
                return Options.TryGetValue(overlay, out own) && own.TryGetValue(name, out value) ? value : fallback;
            }
        }

        public static void SetOption(string overlay, string name, string value)
        {
            lock (Gate)
            {
                Dictionary<string, string> own;
                if (!Options.TryGetValue(overlay, out own))
                {
                    own = new Dictionary<string, string>();
                    Options[overlay] = own;
                }

                own[name] = value;
            }

            Save();
            RaiseChanged();
        }

        /// <summary>Removes all design options of one overlay, so it uses its defaults again.</summary>
        public static void ClearOptions(string overlay)
        {
            lock (Gate)
            {
                Options.Remove(overlay);
            }

            Save();
            RaiseChanged();
        }

        public static bool IsEnabled(string overlay)
        {
            lock (Gate)
            {
                return EnabledOverlays.Contains(overlay);
            }
        }

        public static void SetEnabled(string overlay, bool enabled)
        {
            lock (Gate)
            {
                if (enabled)
                {
                    EnabledOverlays.Add(overlay);
                }
                else
                {
                    EnabledOverlays.Remove(overlay);
                }
            }

            Save();
            RaiseChanged();
        }

        /// <summary>A copy of the saved position, or null when the overlay was never placed.</summary>
        public static OverlayPlacement GetPlacement(string overlay)
        {
            lock (Gate)
            {
                OverlayPlacement placement;
                return Placements.TryGetValue(overlay, out placement) ? placement.Copy() : null;
            }
        }

        public static void SetPlacement(string overlay, OverlayPlacement placement)
        {
            lock (Gate)
            {
                Placements[overlay] = placement.Copy();
            }

            Save();
        }

        // ---------------------------------------------------------------- the layout: places and sizes, one for each monitor setup

        /// <summary>The options that are the size of an overlay (what the corners change in edit mode).</summary>
        private static readonly Dictionary<string, string[]> SizeOptions = new Dictionary<string, string[]>
        {
            { OverlayData.StandingsKey, new[] { "Scale" } },
            { OverlayData.RelativesKey, new[] { "Scale" } },
            { BattleBarOptions.Key, new[] { "Scale" } },
            { OverlayData.TrackMapKey, new[] { "TrackSize", "RingSize", "Length" } }
        };

        /// <summary>
        /// Puts the layout of this monitor setup in use and keeps the one used so far for its own setup. A setup seen for the
        /// first time starts with the layout used so far. Returns whether the setup is another one.
        /// </summary>
        public static bool UseSetup(string setup)
        {
            lock (Gate)
            {
                if (string.IsNullOrEmpty(setup) || setup == _setup)
                {
                    return false;
                }

                if (!string.IsNullOrEmpty(_setup))
                {
                    Layouts[_setup] = new JObject { { "Placements", PlacementsToJson() }, { "Sizes", SizesNow() } };
                }

                JObject layout;
                if (Layouts.TryGetValue(setup, out layout))
                {
                    Placements.Clear();
                    ReadPlacements(layout["Placements"] as JObject);
                    foreach (string overlay in SizeOptions.Keys)
                    {
                        PutSizes(overlay, layout["Sizes"] as JObject);
                    }

                    Layouts.Remove(setup);      // in use now, see Placements and Options
                }

                _setup = setup;
            }

            Save();
            RaiseChanged();
            return true;
        }

        /// <summary>The sizes of all overlays as they are now (only those that were ever changed), for RestoreSize.</summary>
        public static JObject TakeSizes()
        {
            lock (Gate)
            {
                return SizesNow();
            }
        }

        /// <summary>Gives one overlay the size it had when TakeSizes was called.</summary>
        public static void RestoreSize(string overlay, JObject sizes)
        {
            lock (Gate)
            {
                PutSizes(overlay, sizes);
            }

            Save();
            RaiseChanged();
        }

        /// <summary>Default places and sizes for the monitor setup in use; the other setups keep theirs.</summary>
        public static void ResetLayout()
        {
            lock (Gate)
            {
                Placements.Clear();
                foreach (string overlay in SizeOptions.Keys)
                {
                    PutSizes(overlay, null);
                }
            }

            Save();
            RaiseChanged();
        }

        private static JObject SizesNow()
        {
            JObject sizes = new JObject();
            foreach (KeyValuePair<string, string[]> overlay in SizeOptions)
            {
                JObject values = new JObject();
                Dictionary<string, string> own;
                if (Options.TryGetValue(overlay.Key, out own))
                {
                    foreach (string name in overlay.Value)
                    {
                        string value;
                        if (own.TryGetValue(name, out value))
                        {
                            values[name] = value;
                        }
                    }
                }

                sizes[overlay.Key] = values;
            }

            return sizes;
        }

        /// <summary>Sets the size options of one overlay; one that is not in the sizes goes back to its default.</summary>
        private static void PutSizes(string overlay, JObject sizes)
        {
            JObject values = sizes == null ? null : sizes[overlay] as JObject;
            Dictionary<string, string> own;
            if (!Options.TryGetValue(overlay, out own))
            {
                own = new Dictionary<string, string>();
                Options[overlay] = own;
            }

            foreach (string name in SizeOptions[overlay])
            {
                string value = values == null ? null : (string)values[name];
                if (value == null)
                {
                    own.Remove(name);
                }
                else
                {
                    own[name] = value;
                }
            }
        }

        private static JObject PlacementsToJson()
        {
            JObject placements = new JObject();
            foreach (KeyValuePair<string, OverlayPlacement> pair in Placements)
            {
                placements[pair.Key] = new JObject
                {
                    { "Screen", pair.Value.Screen }, { "ScreenId", pair.Value.ScreenId }, { "MainScreen", pair.Value.MainScreen },
                    { "X", pair.Value.X }, { "Y", pair.Value.Y }, { "W", pair.Value.W }, { "H", pair.Value.H }
                };
            }

            return placements;
        }

        private static void ReadPlacements(JObject placements)
        {
            if (placements == null)
            {
                return;
            }

            foreach (JProperty property in placements.Properties())
            {
                JObject value = property.Value as JObject;
                if (value != null)
                {
                    Placements[property.Name] = new OverlayPlacement
                    {
                        Screen = (string)value["Screen"],
                        ScreenId = (string)value["ScreenId"],
                        MainScreen = (bool?)value["MainScreen"] ?? false,
                        X = (double?)value["X"] ?? 0,
                        Y = (double?)value["Y"] ?? 0,
                        W = (double?)value["W"] ?? 0,
                        H = (double?)value["H"] ?? 0
                    };
                }
            }
        }

        private static void RaiseChanged()
        {
            Action handler = Changed;
            if (handler == null)
            {
                return;
            }

            try
            {
                handler();
            }
            catch (Exception ex)
            {
                PluginLog.Info("Overlay settings: " + ex.Message);
            }
        }

        /// <summary>The allowed rate nearest to a stored value (older versions allowed 20, 30 and 60 and a value per overlay).</summary>
        private static int Snap(int rate)
        {
            int best = Rates[0];
            foreach (int allowed in Rates)
            {
                if (Math.Abs(allowed - rate) < Math.Abs(best - rate))
                {
                    best = allowed;
                }
            }

            return best;
        }

        private static void Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                JObject json = JObject.Parse(File.ReadAllText(FilePath));
                JToken global = json["GlobalRate"];
                if (global != null && global.Type == JTokenType.Integer)
                {
                    _globalRate = Snap((int)global);
                }

                JToken frameRate = json["FrameRate"];
                if (frameRate != null && frameRate.Type == JTokenType.Integer && Array.IndexOf(FrameRates, (int)frameRate) >= 0)
                {
                    _frameRate = (int)frameRate;
                }

                JToken gpu = json["GpuPriority"];
                if (gpu != null && gpu.Type == JTokenType.String)
                {
                    _gpuRealtime = (string)gpu == "Realtime";
                }

                JToken front = json["OnlyWhenGameInFront"];
                if (front != null && front.Type == JTokenType.Boolean)
                {
                    _onlyWhenGameInFront = (bool)front;
                }

                JToken replays = json["ShowInReplays"];
                if (replays != null && replays.Type == JTokenType.Boolean)
                {
                    _showInReplays = (bool)replays;
                }

                JToken margin = json["AlignMargin"];
                if (margin != null && margin.Type == JTokenType.Integer)
                {
                    _alignMargin = Math.Max(0, Math.Min(MaxAlignMargin, (int)margin));
                }

                JToken garage = json["ShowInGarage"];
                if (garage != null && garage.Type == JTokenType.Boolean)
                {
                    _showInGarage = (bool)garage;
                }

                JArray enabled = json["Enabled"] as JArray;
                if (enabled != null)
                {
                    foreach (JToken name in enabled)
                    {
                        if (name.Type == JTokenType.String)
                        {
                            EnabledOverlays.Add((string)name);
                        }
                    }
                }

                JObject options = json["Options"] as JObject;
                if (options != null)
                {
                    foreach (JProperty overlay in options.Properties())
                    {
                        JObject values = overlay.Value as JObject;
                        if (values == null)
                        {
                            continue;
                        }

                        Dictionary<string, string> entries = new Dictionary<string, string>();
                        foreach (JProperty value in values.Properties())
                        {
                            entries[value.Name] = (string)value.Value;
                        }

                        Options[overlay.Name] = entries;
                    }
                }

                JObject games = json["GameFeatures"] as JObject;
                if (games != null)
                {
                    foreach (JProperty property in games.Properties())
                    {
                        if (property.Value.Type == JTokenType.Integer)
                        {
                            GameFeatures[property.Name] = (int)property.Value;
                        }
                    }
                }

                ReadPlacements(json["Placements"] as JObject);
                _setup = (string)json["Setup"];
                JObject layouts = json["Layouts"] as JObject;
                if (layouts != null)
                {
                    foreach (JProperty property in layouts.Properties())
                    {
                        JObject layout = property.Value as JObject;
                        if (layout != null)
                        {
                            Layouts[property.Name] = layout;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                PluginLog.Info("Overlay settings could not be read, using the defaults: " + ex.Message);
            }
        }

        private static void Save()
        {
            try
            {
                JArray enabled = new JArray();
                JObject placements;
                JObject layouts = new JObject();
                string setup;
                JObject options = new JObject();
                JObject games = new JObject();
                int global;
                bool front;
                bool replays;
                bool garage;
                int alignMargin;
                int frameRate;
                bool gpuRealtime;
                lock (Gate)
                {
                    frameRate = _frameRate;
                    gpuRealtime = _gpuRealtime;
                    global = _globalRate;
                    front = _onlyWhenGameInFront;
                    foreach (KeyValuePair<string, int> pair in GameFeatures)
                    {
                        games[pair.Key] = pair.Value;
                    }

                    replays = _showInReplays;
                    garage = _showInGarage;
                    alignMargin = _alignMargin;
                    foreach (string name in EnabledOverlays)
                    {
                        enabled.Add(name);
                    }

                    foreach (KeyValuePair<string, Dictionary<string, string>> overlay in Options)
                    {
                        JObject values = new JObject();
                        foreach (KeyValuePair<string, string> value in overlay.Value)
                        {
                            values[value.Key] = value.Value;
                        }

                        options[overlay.Key] = values;
                    }

                    placements = PlacementsToJson();
                    setup = _setup;
                    foreach (KeyValuePair<string, JObject> pair in Layouts)
                    {
                        layouts[pair.Key] = pair.Value.DeepClone();
                    }
                }

                Directory.CreateDirectory(ProfileStore.RootFolder);
                File.WriteAllText(FilePath, new JObject
                {
                    { "GlobalRate", global }, { "FrameRate", frameRate }, { "GpuPriority", gpuRealtime ? "Realtime" : "Normal" }, { "OnlyWhenGameInFront", front }, { "ShowInReplays", replays }, { "ShowInGarage", garage }, { "AlignMargin", alignMargin }, { "Enabled", enabled }, { "Options", options }, { "Placements", placements }, { "Setup", setup }, { "Layouts", layouts }, { "GameFeatures", games }
                }.ToString());
            }
            catch (Exception ex)
            {
                PluginLog.Info("Overlay settings could not be saved: " + ex.Message);
            }
        }
    }
}
