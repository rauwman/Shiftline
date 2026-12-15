#if DEBUG
using System.Collections.Generic;

namespace Shiftline.Plugin
{
    /// <summary>
    /// One picture of the gallery (developer tool): which overlay, which invented session, and which design choices
    /// differ from the saved ones. Everything else follows the settings as they are saved.
    /// </summary>
    internal sealed class GalleryVariant
    {
        public string Name { get; set; }                       // file name without extension and background suffix
        public string Overlay { get; set; }                    // OverlayData.StandingsKey, RelativesKey, BattleBarKey or TrackMapKey
        public bool Race { get; set; } = true;                 // the race sample, otherwise the practice sample
        public bool HeaderOn { get; set; } = true;             // false: no header at all (Standings and Relatives)
        public Dictionary<string, string> Choices { get; } = new Dictionary<string, string>();

        public GalleryVariant With(string choice, string value)
        {
            Choices[choice] = value;
            return this;
        }
    }

    /// <summary>The list of pictures made by the gallery exporter. Add a line here for a new picture.</summary>
    internal static class GalleryVariants
    {
        public static List<GalleryVariant> All()
        {
            string standings = OverlayData.StandingsKey;
            List<GalleryVariant> list = new List<GalleryVariant>
            {
                // Standings: the three ways to show several classes, practice, and different headers
                new GalleryVariant { Name = "standings-race-grouped", Overlay = standings }.With("Classes", "Grouped"),
                new GalleryVariant { Name = "standings-race-mixed", Overlay = standings }.With("Classes", "Mixed"),
                new GalleryVariant { Name = "standings-race-by-class", Overlay = standings }.With("Classes", "ByClass"),
                new GalleryVariant { Name = "standings-practice", Overlay = standings, Race = false }.With("Classes", "Grouped"),
                new GalleryVariant { Name = "standings-header-a", Overlay = standings }
                    .With("Classes", "Mixed").With("H.Left", "Sim").With("H.C1", "Temp").With("H.C2", "Sof").With("H.C3", "Laps").With("H.Right", "Time"),
                new GalleryVariant { Name = "standings-header-b", Overlay = standings }
                    .With("Classes", "Mixed").With("H.Left", "Session").With("H.C1", "Track").With("H.C2", "Elapsed").With("H.C3", "Inc").With("H.Right", "Car"),
                new GalleryVariant { Name = "standings-no-header", Overlay = standings, HeaderOn = false }.With("Classes", "Mixed"),

                // Relatives
                new GalleryVariant { Name = "relatives-race", Overlay = OverlayData.RelativesKey },

                // Battle Bar (the running ticker is left out: it moves)
                new GalleryVariant { Name = "battle-bar-race", Overlay = OverlayData.BattleBarKey }.With("Mode", "Cards"),
                new GalleryVariant { Name = "battle-bar-compact", Overlay = OverlayData.BattleBarKey }.With("Mode", "Cards").With("Ahead", "1").With("Behind", "1"),
                new GalleryVariant { Name = "battle-bar-practice", Overlay = OverlayData.BattleBarKey, Race = false }.With("Mode", "Cards"),
                new GalleryVariant { Name = "battle-bar-ticker", Overlay = OverlayData.BattleBarKey }.With("Mode", "Ticker"),

                // Track Map (saved settings, sample track as in the preview)
                new GalleryVariant { Name = "track-map", Overlay = OverlayData.TrackMapKey },
                new GalleryVariant { Name = "track-map-follow", Overlay = OverlayData.TrackMapKey }.With("TrackShapes", "1").With("Camera", "Follow").With("Zoom", "40")
            };

            return list;
        }
    }
}
#endif
