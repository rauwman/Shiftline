using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Shiftline.Plugin
{
    /// <summary>The track line made from SimHub's own map, for a track the plugin has no shape for.</summary>
    internal sealed class SimHubMapResult
    {
        public static readonly SimHubMapResult None = new SimHubMapResult { State = "none" };
        public static readonly SimHubMapResult Pending = new SimHubMapResult { State = "looking" };

        public string State = "none";       // looking, none, found
        public string Source = string.Empty; // own record, cloud
        public string File = string.Empty;
        public TrackLayout Layout;          // null unless found
    }

    /// <summary>
    /// The fallback of the Track Map for tracks without a shape of ours: the map SimHub keeps on this computer, downloaded from
    /// its cloud (PluginsData\&lt;game&gt;\MapRecordsCloud) or recorded by itself (MapRecords). The files are only read; nothing
    /// is downloaded, copied or shipped by the plugin. The cloud map goes first: an own recording can miss a part of the lap.
    /// Read in the background, again when SimHub gets a better one.
    /// </summary>
    internal static class SimHubMaps
    {
        public const string SourceName = "SimHub";
        private const double PointEvery = 5;            // metres between two points of the line
        private const int MinPoints = 200;
        private const int MaxPoints = 4000;
        private const double MaxJump = 0.03;            // a step longer than this part of the line: a broken recording
        private const double MinCover = 0.9;            // the part of the lap a map must have to be used
        private const double StageCover = 0.98;         // a map that misses more is an unfinished lap, not an open track
        private const double OpenGap = 0.05;            // start and end further apart than this part of the length: not a circuit
        private static readonly TimeSpan Recheck = TimeSpan.FromSeconds(15);
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

        private sealed class Entry
        {
            public volatile SimHubMapResult Result = SimHubMapResult.Pending;
            public readonly HashSet<string> Unusable = new HashSet<string>(StringComparer.Ordinal);    // file and time
            public string Stamp = string.Empty;
            public DateTime Checked;
            public bool Busy;
        }

        /// <summary>SimHub's map of the running track; Pending while it is read for the first time.</summary>
        public static SimHubMapResult For(StandingsSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.HasData || snapshot.IsSample)
            {
                return SimHubMapResult.None;
            }

            string game = snapshot.Game ?? string.Empty;
            string[] codes = TrackAlignment.SimHubCodes(snapshot);
            if (game.Length == 0 || codes.Length == 0)
            {
                return SimHubMapResult.None;
            }

            string key = game + "/" + string.Join("/", codes);
            Entry entry;
            bool first;
            lock (Gate)
            {
                if (!Entries.TryGetValue(key, out entry))
                {
                    entry = new Entry();
                    Entries[key] = entry;
                }

                if (entry.Busy || DateTime.UtcNow - entry.Checked < Recheck)
                {
                    return entry.Result;
                }

                entry.Busy = true;
                first = entry.Checked == default(DateTime);
                entry.Checked = DateTime.UtcNow;
            }

            double length = snapshot.TrackLengthM;
            string name = string.IsNullOrWhiteSpace(snapshot.TrackName) ? codes[0] : snapshot.TrackName.Trim();
            if (first)
            {
                // the first time right away (a few milliseconds): otherwise the map shows the line for a moment, and the window
                // takes the size of the line before the one of the map
                Work(entry, game, codes, name, length);
                return entry.Result;
            }

            Task.Run(() => Work(entry, game, codes, name, length));
            return entry.Result;
        }

        /// <summary>
        /// True for the rally games: without any map their tracks count as stages (a line), those of all other games as circuits.
        /// </summary>
        public static bool IsStageGame(string game)
        {
            string name = game ?? string.Empty;
            return name.IndexOf("DirtRally", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Dirt4", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("WRC", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("RichardBurns", StringComparison.OrdinalIgnoreCase) >= 0
                || name.StartsWith("RBR", StringComparison.OrdinalIgnoreCase);
        }

        private static void Work(Entry entry, string game, string[] codes, string name, double length)
        {
            string code = codes[0];
            try
            {
                string[] files = { TrackAlignment.CloudMap(game, codes, length), TrackAlignment.OwnMap(game, codes) };
                for (int i = 0; i < files.Length; i++)
                {
                    string file = files[i];
                    if (file == null)
                    {
                        continue;
                    }

                    string stamp = file + "|" + File.GetLastWriteTimeUtc(file).Ticks;
                    if (stamp == entry.Stamp)
                    {
                        return;     // the same map as before
                    }

                    if (entry.Unusable.Contains(stamp))
                    {
                        continue;
                    }

                    TrackLayout layout = Read(file, code, name);
                    if (layout == null)
                    {
                        entry.Unusable.Add(stamp);
                        PluginLog.Info("Track Map: SimHub's map " + Path.GetFileName(file) + " cannot be used (empty or incomplete).");
                        continue;
                    }

                    entry.Result = new SimHubMapResult { State = "found", Source = i == 0 ? "cloud" : "own record", File = file, Layout = layout };
                    entry.Stamp = stamp;
                    PluginLog.Info("Track Map: no track shape for " + code + ", SimHub's map is used (" + entry.Result.Source + ").");
                    return;
                }

                entry.Result = SimHubMapResult.None;
                entry.Stamp = string.Empty;
            }
            catch (Exception ex)
            {
                // the next check tries again (SimHub may be writing the file)
                if (entry.Result.Layout == null)
                {
                    entry.Result = SimHubMapResult.None;
                }

                PluginLog.Info("Track Map: SimHub map for " + code + " could not be read: " + ex.Message);
            }
            finally
            {
                entry.Busy = false;
            }
        }

        /// <summary>A map file as a track layout; null when it is empty, broken or misses too much of the lap.</summary>
        internal static TrackLayout Read(string file, string code, string name)
        {
            return new FileInfo(file).Length == 0 ? null : Build(TrackAlignment.ReadMap(file), code, name);
        }

        private static TrackLayout Build(List<double[]> map, string code, string name)
        {
            if (map.Count < 50)
            {
                return null;
            }

            map = map.OrderBy(m => m[0]).ToList();
            double length = 0;
            double jump = 0;
            for (int i = 1; i < map.Count; i++)
            {
                double step = Distance(map[i - 1], map[i]);
                length += step;
                jump = Math.Max(jump, step);
            }

            double[] first = map[0];
            double[] last = map[map.Count - 1];
            double cover = last[0] - first[0];
            if (!(length > 0) || double.IsInfinity(length) || jump > MaxJump * length || cover < MinCover)
            {
                return null;
            }

            double gap = Distance(last, first);
            bool closed = gap <= OpenGap * length || cover < StageCover;
            if (closed)
            {
                length += gap;
            }

            // point i lies at LapDistPct i/N (closed) or i/(N-1) (open), as in the track data; SimHub's recording is in the game's
            // lap, so the start fits without a shift. The ground plane of all games is x to the east and z to the south.
            int count = (int)Math.Max(MinPoints, Math.Min(MaxPoints, Math.Round(length / PointEvery)));
            Point[] points = new Point[count];
            for (int i = 0; i < count; i++)
            {
                double pct = closed ? i / (double)count : i / (double)(count - 1);
                Vector at = !closed && pct <= first[0] ? new Vector(first[1], first[2])
                    : !closed && pct >= last[0] ? new Vector(last[1], last[2])
                    : TrackAlignment.Interpolate(map, pct);
                points[i] = new Point(at.X, -at.Y);
            }

            return new TrackLayout
            {
                Id = "simhub_" + code,
                Name = name,
                Source = SourceName,
                LengthM = length,
                Closed = closed,
                Points = points
            };
        }

        private static double Distance(double[] a, double[] b)
        {
            double x = a[1] - b[1];
            double y = a[2] - b[2];
            return Math.Sqrt(x * x + y * y);
        }
    }
}
