using System;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Owns the overlay windows. Everything here runs on SimHub's UI thread: a timer per overlay reads the latest data snapshot
    /// (OverlayData.Current) at the update rate of the main settings. A switched-on overlay shows when there is data, and always in edit
    /// mode, so it can be placed without a session.
    /// </summary>
    public static class OverlayHost
    {
        private static Dispatcher _dispatcher;
        private static OverlayWindow _standingsWindow;
        private static IStandingsView _standingsView;
        private static DispatcherTimer _standingsTimer;
        private static OverlayWindow _battleWindow;
        private static IBattleBarView _battleView;
        private static DispatcherTimer _battleTimer;
        private static StandingsFeatures _battleFeatures = StandingsFeatures.All;
        private static OverlayWindow _relativesWindow;
        private static IStandingsView _relativesView;
        private static DispatcherTimer _relativesTimer;
        private static StandingsFeatures _relativesFeatures = StandingsFeatures.All;
        private static bool _relativesRace = true;         // whether the relatives are laid out for a race (the iRating change needs room only there)
        private static OverlayWindow _trackWindow;
        private static ITrackMapView _trackView;
        private static DispatcherTimer _trackTimer;
        private static TimeSpan _trackSampleInterval = TimeSpan.FromMilliseconds(100);
        private static long _trackSeenSequence = -1;
        private static DateTime _trackNextSample = DateTime.MinValue;
        private static bool _edit;
        private static JObject _sizesAtEdit;            // the sizes when edit mode was switched on: a double click on a corner goes back to them
        private static DispatcherTimer _screensTimer;   // runs while Windows is changing the screens
        private static bool _placing;                   // the windows get the places of a layout: the map must not save its own

        /// <summary>Raised on the UI thread after edit mode was switched.</summary>
        public static event Action EditModeChanged;

        public static bool EditMode
        {
            get { return _edit; }
        }

        /// <summary>Called once from Init. Safe when there is no WPF application.</summary>
        public static void Start()
        {
            // the track shapes load in the background at start, so the Track Map page and overlay have them when first shown
            TrackLibrary.EnsureLoading();
            _dispatcher = Application.Current != null ? Application.Current.Dispatcher : null;
            if (_dispatcher == null)
            {
                return;
            }

            _dispatcher.BeginInvoke(new Action(() =>
            {
                OverlaySettings.Changed += () => OnUi(Sync);
                OverlaySettings.Changed += () => OnUi(() =>
                {
                    GpuPriority.Apply();
                    OverlayWindow.SendFrameRateToAll();
                });
                GpuPriority.Apply();
                HtmlHost.Prewarm();         // start the browser now, not on the first overlay or preview
                _standingsTimer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher);
                _standingsTimer.Tick += (sender, args) => TickStandings();
                _battleTimer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher);
                _battleTimer.Tick += (sender, args) => TickBattleBar();
                _relativesTimer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher);
                _relativesTimer.Tick += (sender, args) => TickRelatives();
                _trackTimer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher);
                _trackTimer.Tick += (sender, args) => TickTrackMap();
                _screensTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
                _screensTimer.Tick += (sender, args) =>
                {
                    _screensTimer.Stop();
                    ScreensChanged();
                };
                SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
                OverlaySettings.UseSetup(OverlayScreens.Setup());
                Sync();
            }));
        }

        /// <summary>Called from End: closes the windows.</summary>
        public static void Stop()
        {
            GpuPriority.Reset();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            if (_dispatcher == null)
            {
                return;
            }

            try
            {
                _dispatcher.Invoke(new Action(() =>
                {
                    if (_screensTimer != null)
                    {
                        _screensTimer.Stop();
                    }

                    if (_standingsTimer != null)
                    {
                        _standingsTimer.Stop();
                    }

                    if (_standingsWindow != null)
                    {
                        _standingsWindow.Close();
                        _standingsWindow = null;
                    }

                    if (_battleTimer != null)
                    {
                        _battleTimer.Stop();
                    }

                    if (_battleWindow != null)
                    {
                        _battleWindow.Close();
                        _battleWindow = null;
                    }

                    if (_relativesTimer != null)
                    {
                        _relativesTimer.Stop();
                    }

                    if (_relativesWindow != null)
                    {
                        _relativesWindow.Close();
                        _relativesWindow = null;
                    }

                    if (_trackTimer != null)
                    {
                        _trackTimer.Stop();
                    }

                    if (_trackWindow != null)
                    {
                        _trackWindow.Close();
                        _trackWindow = null;
                    }
                }));
            }
            catch (Exception ex)
            {
                PluginLog.Info("Closing the overlays failed: " + ex.Message);
            }
        }

        public static void ToggleEditMode()
        {
            SetEditMode(!_edit);
        }

        public static void SetEditMode(bool edit)
        {
            OnUi(() =>
            {
                if (_edit == edit)
                {
                    return;
                }

                _edit = edit;
                _sizesAtEdit = OverlaySettings.TakeSizes();
                PluginLog.Info("Overlay edit mode " + (edit ? "on" : "off"));
                if (_standingsWindow != null)
                {
                    _standingsWindow.SetEditMode(edit);
                }

                if (_battleWindow != null)
                {
                    _battleWindow.SetEditMode(edit);
                }

                if (_relativesWindow != null)
                {
                    _relativesWindow.SetEditMode(edit);
                }

                if (_trackWindow != null)
                {
                    _trackWindow.SetEditMode(edit);
                }

                Sync();
                Action handler = EditModeChanged;
                if (handler != null)
                {
                    handler();
                }
            });
        }

        /// <summary>Default places and sizes for the monitors in use; the layouts of other monitors stay.</summary>
        public static void ResetLayout()
        {
            OnUi(() => PlaceAll(OverlaySettings.ResetLayout));
        }

        /// <summary>Windows reports several steps when monitors come and go: wait until it is quiet.</summary>
        private static void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            OnUi(() =>
            {
                _screensTimer.Stop();
                _screensTimer.Start();
            });
        }

        /// <summary>
        /// The layout of the monitors connected now. The windows are placed also when the monitors are the same as before: Windows
        /// moves windows when a screen goes, and does not move them back.
        /// </summary>
        private static void ScreensChanged()
        {
            OverlayScreens.Refresh();
            PlaceAll(() =>
            {
                if (OverlaySettings.UseSetup(OverlayScreens.Setup()))
                {
                    PluginLog.Info("Overlays: other monitors, using their layout.");
                }
            });
        }

        /// <summary>Changes the saved layout and moves all windows to their places in it.</summary>
        private static void PlaceAll(Action change)
        {
            _placing = true;
            try
            {
                change();       // raises Changed: the windows get their sizes
                foreach (OverlayWindow window in new[] { _standingsWindow, _battleWindow, _relativesWindow, _trackWindow })
                {
                    if (window != null)
                    {
                        window.RestorePlacement();
                    }
                }
            }
            finally
            {
                _placing = false;
            }

            _sizesAtEdit = OverlaySettings.TakeSizes();
        }

        /// <summary>Applies the settings: timer rate, and whether the window should exist.</summary>
        private static void Sync()
        {
            if (_standingsTimer == null)
            {
                return;
            }

            SyncBattleBar();
            SyncRelatives();
            SyncTrackMap();

            bool enabled = OverlaySettings.IsEnabled(OverlayData.StandingsKey);
            if (!enabled)
            {
                _standingsTimer.Stop();
                if (_standingsWindow != null)
                {
                    _standingsWindow.Hide();
                }

                return;
            }

            if (_standingsView != null)
            {
                _standingsView.ApplyOptions(StandingsOptions.Load().ForFeatures(_standingsFeatures));
                if (_standingsWindow != null)
                {
                    _standingsWindow.SetFixedSize(_standingsView.DesignSize);
                }
            }

            _standingsTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / OverlaySettings.GlobalRate);
            _standingsTimer.Start();
            TickStandings();
        }

        private static void TickStandings()
        {
            try
            {
                bool enabled = OverlaySettings.IsEnabled(OverlayData.StandingsKey);
                StandingsSnapshot snapshot = OverlayData.Current;
                bool inGame = snapshot.HasData
                    && (!OverlaySettings.OnlyWhenGameInFront || GameFocus.IsGameInFront(snapshot.Game))
                    && (OverlaySettings.ShowInReplays || !snapshot.IsReplay)
                    && (OverlaySettings.ShowInGarage || !snapshot.IsInGarage);
                bool show = enabled && (_edit || inGame);
                if (!show)
                {
                    if (_standingsWindow != null && _standingsWindow.IsVisible)
                    {
                        _standingsWindow.Hide();
                    }

                    return;
                }

                if (_standingsWindow == null)
                {
                    StandingsHtmlView html = new StandingsHtmlView { InRace = _standingsRace };
                    html.ApplyOptions(StandingsOptions.Load().ForFeatures(_standingsFeatures));
                    _standingsView = html;
                    _standingsWindow = new OverlayWindow(OverlayData.StandingsKey, "Standings", StandingsHtmlView.Page, html.DesignSize);
                    html.Attach(_standingsWindow);

                    _standingsWindow.SetEditMode(_edit);
                    _standingsWindow.SetFixedSize(_standingsView.DesignSize);
                    _standingsWindow.HeightDragging += StandingsHeightDragging;
                    _standingsWindow.HeightDragged += StandingsHeightDragged;
                    _standingsWindow.WidthDragging += StandingsWidthDragging;
                    _standingsWindow.WidthDragged += StandingsWidthDragged;
                    _standingsWindow.CornerDragging += (pulled, start) => StandingsWidthDragging(CornerFactor(pulled, start));
                    _standingsWindow.CornerDragged += StandingsWidthDragged;
                    _standingsWindow.CornerReset += () =>
                    {
                        OverlaySettings.RestoreSize(OverlayData.StandingsKey, _sizesAtEdit);
                        _standingsWindow.SetFixedSize(_standingsView.DesignSize);
                    };
                }

                // In edit mode without a session the overlay shows invented data, so it can be sized and placed.
                StandingsSnapshot shown = snapshot.HasData
                    ? snapshot
                    : StandingsSample.Create(true).As(OverlayData.PreviewFeatures(), OverlayData.SelectedGame);
                if (shown.Features != _standingsFeatures)
                {
                    // Another game: hide the columns it cannot fill (or show them again).
                    _standingsFeatures = shown.Features;
                    _standingsView.ApplyOptions(StandingsOptions.Load().ForFeatures(_standingsFeatures));
                    _standingsWindow.SetFixedSize(_standingsView.DesignSize);
                }

                if (shown.IsRace != _standingsRace)
                {
                    // Practice or qualifying after a race (or the other way round): the iRating column changes its width.
                    _standingsRace = shown.IsRace;
                    _standingsView.InRace = shown.IsRace;
                    _standingsView.ApplyOptions(StandingsOptions.Load().ForFeatures(_standingsFeatures));
                    _standingsWindow.SetFixedSize(_standingsView.DesignSize);
                }

                _standingsView.Update(shown);
                if (!_standingsWindow.IsVisible)
                {
                    _standingsWindow.Show();
                }
            }
            catch (Exception ex)
            {
                _standingsTimer.Stop();
                PluginLog.Info("Standings overlay stopped: " + ex);
            }
        }

        /// <summary>
        /// A corner scales the whole overlay: the move along the window's diagonal, as a factor of the size at the start. Both
        /// moves count together, so a slanted pull does not flip between them, and the corner stays near the mouse.
        /// </summary>
        private static double CornerFactor(Size pulled, Size start)
        {
            double width = Math.Max(1, start.Width);
            double height = Math.Max(1, start.Height);
            double grown = (pulled.Width - width) * width + (pulled.Height - height) * height;
            return Math.Max(0.05, 1 + grown / (width * width + height * height));
        }

        private static int _draggedRows;
        private static StandingsFeatures _standingsFeatures = StandingsFeatures.All;
        private static bool _standingsRace = true;         // whether the standings are laid out for a race (the iRating change needs room only there)

        /// <summary>Pulling the bottom edge shows more or fewer rows right away; they are saved when the edge is released.</summary>
        private static void StandingsHeightDragging(double height)
        {
            int rows = _standingsView.RowsForHeight(height);
            if (rows == _draggedRows)
            {
                return;
            }

            _draggedRows = rows;
            _standingsView.ApplyOptions(StandingsOptions.Load().ForFeatures(_standingsFeatures).WithRows(rows));
            RefreshStandingsNow();
        }

        private static double _scaleAtDragStart;
        private static double _draggedScale;

        /// <summary>Pulling the right edge makes everything larger or smaller; the size is saved when the edge is released.</summary>
        private static void StandingsWidthDragging(double factor)
        {
            if (_scaleAtDragStart <= 0)
            {
                _scaleAtDragStart = StandingsOptions.Load().Scale;
            }

            double scale = Math.Max(0.5, Math.Min(3, _scaleAtDragStart * factor));
            if (Math.Abs(scale - _draggedScale) < 0.01)
            {
                return;
            }

            _draggedScale = scale;
            _standingsView.ApplyOptions(StandingsOptions.Load().ForFeatures(_standingsFeatures).WithScale(scale));
            RefreshStandingsNow();
        }

        private static void StandingsWidthDragged()
        {
            double scale = _draggedScale > 0 ? _draggedScale : StandingsOptions.Load().Scale;
            _scaleAtDragStart = 0;
            _draggedScale = 0;
            StandingsOptions.SetScale(scale);         // raises Changed: the window snaps to the saved (rounded) size
            _standingsWindow.SetFixedSize(_standingsView.DesignSize);
        }

        private static void RefreshStandingsNow()
        {
            StandingsSnapshot snapshot = OverlayData.Current;
            _standingsView.Update(snapshot.HasData ? snapshot : StandingsSample.Create(true).As(OverlayData.PreviewFeatures(), OverlayData.SelectedGame));
            _standingsWindow.SetFixedSize(_standingsView.DesignSize);
        }

        private static void StandingsHeightDragged(double height)
        {
            int rows = _standingsView.RowsForHeight(height);
            _draggedRows = 0;
            StandingsOptions.SetRows(rows);           // raises Changed: the window snaps to the exact size of these rows
            _standingsWindow.SetFixedSize(_standingsView.DesignSize);
        }

        // ---------------------------------------------------------------- Battle Bar

        private static void SyncBattleBar()
        {
            if (!OverlaySettings.IsEnabled(OverlayData.BattleBarKey))
            {
                _battleTimer.Stop();
                if (_battleWindow != null)
                {
                    _battleWindow.Hide();
                }

                return;
            }

            if (_battleView != null)
            {
                _battleView.ApplyOptions(BattleBarOptions.Load().ForFeatures(_battleFeatures));
                if (_battleWindow != null)
                {
                    _battleWindow.SetFixedSize(_battleView.DesignSize);
                }
            }

            _battleTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / OverlaySettings.GlobalRate);
            _battleTimer.Start();
            TickBattleBar();
        }

        private static StandingsSnapshot BattleSnapshot()
        {
            StandingsSnapshot snapshot = OverlayData.Current;
            return snapshot.HasData ? snapshot : StandingsSample.Create(true).As(OverlayData.PreviewFeatures(), OverlayData.SelectedGame);
        }

        private static void TickBattleBar()
        {
            try
            {
                bool enabled = OverlaySettings.IsEnabled(OverlayData.BattleBarKey);
                StandingsSnapshot snapshot = OverlayData.Current;
                bool inGame = snapshot.HasData
                    && (!OverlaySettings.OnlyWhenGameInFront || GameFocus.IsGameInFront(snapshot.Game))
                    && (OverlaySettings.ShowInReplays || !snapshot.IsReplay)
                    && (OverlaySettings.ShowInGarage || !snapshot.IsInGarage)
                    && BattleBarModel.ShowsIn(BattleBarOptions.Load(), snapshot);
                if (!enabled || !(_edit || inGame))
                {
                    if (_battleWindow != null && _battleWindow.IsVisible)
                    {
                        _battleWindow.Hide();
                    }

                    return;
                }

                if (_battleWindow == null)
                {
                    BattleBarHtmlView html = new BattleBarHtmlView();
                    html.ApplyOptions(BattleBarOptions.Load().ForFeatures(_battleFeatures));
                    _battleView = html;
                    _battleWindow = new OverlayWindow(OverlayData.BattleBarKey, "Battle Bar", BattleBarHtmlView.Page, html.DesignSize);
                    html.Attach(_battleWindow);

                    _battleWindow.SetEditMode(_edit);
                    _battleWindow.SetFixedSize(_battleView.DesignSize);
                    _battleWindow.WidthDragging += factor => BattleScaleDragging(factor);
                    _battleWindow.WidthDragged += BattleScaleDragged;
                    _battleWindow.HeightDragging += height =>
                    {
                        if (_battleHeightAtStart <= 0)
                        {
                            _battleHeightAtStart = _battleWindow.Height;
                        }

                        BattleScaleDragging(height / Math.Max(1, _battleHeightAtStart));
                    };
                    _battleWindow.HeightDragged += height => BattleScaleDragged();
                    _battleWindow.CornerDragging += (pulled, start) => BattleScaleDragging(CornerFactor(pulled, start));
                    _battleWindow.CornerDragged += BattleScaleDragged;
                    _battleWindow.CornerReset += () =>
                    {
                        OverlaySettings.RestoreSize(BattleBarOptions.Key, _sizesAtEdit);
                        _battleWindow.SetFixedSize(_battleView.DesignSize);
                    };
                }

                StandingsSnapshot shown = BattleSnapshot();
                if (shown.Features != _battleFeatures)
                {
                    _battleFeatures = shown.Features;
                    _battleView.ApplyOptions(BattleBarOptions.Load().ForFeatures(_battleFeatures));
                    _battleWindow.SetFixedSize(_battleView.DesignSize);
                }

                _battleView.Update(shown);
                if (!_battleWindow.IsVisible)
                {
                    _battleWindow.Show();
                }
            }
            catch (Exception ex)
            {
                _battleTimer.Stop();
                PluginLog.Info("Battle Bar stopped: " + ex);
            }
        }

        private static double _battleScaleAtStart;
        private static double _battleHeightAtStart;
        private static double _battleScale;

        /// <summary>Pulling the right or the bottom edge makes the bar larger or smaller; saved when the edge is released.</summary>
        private static void BattleScaleDragging(double factor)
        {
            if (_battleScaleAtStart <= 0)
            {
                _battleScaleAtStart = BattleBarOptions.Load().Scale;
            }

            double scale = Math.Max(0.5, Math.Min(3, _battleScaleAtStart * factor));
            if (Math.Abs(scale - _battleScale) < 0.01)
            {
                return;
            }

            _battleScale = scale;
            _battleView.ApplyOptions(BattleBarOptions.Load().ForFeatures(_battleFeatures).WithScale(scale));
            _battleView.Update(BattleSnapshot());
            _battleWindow.SetFixedSize(_battleView.DesignSize);
        }

        private static void BattleScaleDragged()
        {
            double scale = _battleScale > 0 ? _battleScale : BattleBarOptions.Load().Scale;
            _battleScaleAtStart = 0;
            _battleHeightAtStart = 0;
            _battleScale = 0;
            BattleBarOptions.SetScale(scale);         // raises Changed: the window snaps to the saved (rounded) size
            _battleWindow.SetFixedSize(_battleView.DesignSize);
        }

        // ---------------------------------------------------------------- Relatives

        private static void SyncRelatives()
        {
            if (!OverlaySettings.IsEnabled(OverlayData.RelativesKey))
            {
                _relativesTimer.Stop();
                if (_relativesWindow != null)
                {
                    _relativesWindow.Hide();
                }

                return;
            }

            if (_relativesView != null)
            {
                _relativesView.ApplyOptions(StandingsOptions.Load(OverlayData.RelativesKey).ForFeatures(_relativesFeatures));
                if (_relativesWindow != null)
                {
                    _relativesWindow.SetFixedSize(_relativesView.DesignSize);
                }
            }

            _relativesTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / OverlaySettings.GlobalRate);
            _relativesTimer.Start();
            TickRelatives();
        }

        /// <summary>The data, or invented cars spread around the lap in edit mode without a session.</summary>
        private static StandingsSnapshot RelativesSnapshot()
        {
            StandingsSnapshot snapshot = OverlayData.Current;
            return snapshot.HasData ? snapshot : StandingsSample.OnTrack(StandingsSample.Create(true)).As(OverlayData.PreviewFeatures(), OverlayData.SelectedGame);
        }

        private static void TickRelatives()
        {
            try
            {
                bool enabled = OverlaySettings.IsEnabled(OverlayData.RelativesKey);
                StandingsSnapshot snapshot = OverlayData.Current;
                bool inGame = snapshot.HasData
                    && (!OverlaySettings.OnlyWhenGameInFront || GameFocus.IsGameInFront(snapshot.Game))
                    && (OverlaySettings.ShowInReplays || !snapshot.IsReplay)
                    && (OverlaySettings.ShowInGarage || !snapshot.IsInGarage);
                if (!enabled || !(_edit || inGame))
                {
                    if (_relativesWindow != null && _relativesWindow.IsVisible)
                    {
                        _relativesWindow.Hide();
                    }

                    return;
                }

                if (_relativesWindow == null)
                {
                    StandingsHtmlView html = new StandingsHtmlView(OverlayData.RelativesKey) { InRace = _relativesRace };
                    html.ApplyOptions(StandingsOptions.Load(OverlayData.RelativesKey).ForFeatures(_relativesFeatures));
                    _relativesView = html;
                    _relativesWindow = new OverlayWindow(OverlayData.RelativesKey, "Relatives", StandingsHtmlView.Page, html.DesignSize);
                    html.Attach(_relativesWindow);

                    _relativesWindow.SetEditMode(_edit);
                    _relativesWindow.SetFixedSize(_relativesView.DesignSize);
                    // the number of rows follows from the cars in front and behind: both edges change the size
                    _relativesWindow.WidthDragging += factor => RelativesScaleDragging(factor);
                    _relativesWindow.WidthDragged += RelativesScaleDragged;
                    _relativesWindow.HeightDragging += height =>
                    {
                        if (_relativesHeightAtStart <= 0)
                        {
                            _relativesHeightAtStart = _relativesWindow.Height;
                        }

                        RelativesScaleDragging(height / Math.Max(1, _relativesHeightAtStart));
                    };
                    _relativesWindow.HeightDragged += height => RelativesScaleDragged();
                    _relativesWindow.CornerDragging += (pulled, start) => RelativesScaleDragging(CornerFactor(pulled, start));
                    _relativesWindow.CornerDragged += RelativesScaleDragged;
                    _relativesWindow.CornerReset += () =>
                    {
                        OverlaySettings.RestoreSize(OverlayData.RelativesKey, _sizesAtEdit);
                        _relativesWindow.SetFixedSize(_relativesView.DesignSize);
                    };
                }

                StandingsSnapshot shown = RelativesSnapshot();
                if (shown.Features != _relativesFeatures)
                {
                    _relativesFeatures = shown.Features;
                    _relativesView.ApplyOptions(StandingsOptions.Load(OverlayData.RelativesKey).ForFeatures(_relativesFeatures));
                    _relativesWindow.SetFixedSize(_relativesView.DesignSize);
                }

                if (shown.IsRace != _relativesRace)
                {
                    _relativesRace = shown.IsRace;
                    _relativesView.InRace = shown.IsRace;
                    _relativesView.ApplyOptions(StandingsOptions.Load(OverlayData.RelativesKey).ForFeatures(_relativesFeatures));
                    _relativesWindow.SetFixedSize(_relativesView.DesignSize);
                }

                _relativesView.Update(shown);
                if (!_relativesWindow.IsVisible)
                {
                    _relativesWindow.Show();
                }
            }
            catch (Exception ex)
            {
                _relativesTimer.Stop();
                PluginLog.Info("Relatives stopped: " + ex);
            }
        }

        private static double _relativesScaleAtStart;
        private static double _relativesHeightAtStart;
        private static double _relativesScale;

        private static void RelativesScaleDragging(double factor)
        {
            if (_relativesScaleAtStart <= 0)
            {
                _relativesScaleAtStart = StandingsOptions.Load(OverlayData.RelativesKey).Scale;
            }

            double scale = Math.Max(0.5, Math.Min(3, _relativesScaleAtStart * factor));
            if (Math.Abs(scale - _relativesScale) < 0.01)
            {
                return;
            }

            _relativesScale = scale;
            _relativesView.ApplyOptions(StandingsOptions.Load(OverlayData.RelativesKey).ForFeatures(_relativesFeatures).WithScale(scale));
            _relativesView.Update(RelativesSnapshot());
            _relativesWindow.SetFixedSize(_relativesView.DesignSize);
        }

        private static void RelativesScaleDragged()
        {
            double scale = _relativesScale > 0 ? _relativesScale : StandingsOptions.Load(OverlayData.RelativesKey).Scale;
            _relativesScaleAtStart = 0;
            _relativesHeightAtStart = 0;
            _relativesScale = 0;
            StandingsOptions.SetScale(scale, OverlayData.RelativesKey);       // raises Changed: the window snaps to the saved size
            _relativesWindow.SetFixedSize(_relativesView.DesignSize);
        }

        // ---------------------------------------------------------------- Track Map

        private static void SyncTrackMap()
        {
            if (!OverlaySettings.IsEnabled(OverlayData.TrackMapKey))
            {
                _trackTimer.Stop();
                if (_trackWindow != null)
                {
                    _trackWindow.Hide();
                }

                return;
            }

            if (_trackView != null)
            {
                _trackView.ApplyOptions(TrackMapOptions.Load());
                if (_trackWindow != null)
                {
                    FitTrackWindow();
                }
            }

            // The map looks for new data about every frame (cheap: it only reads the snapshot's number), so it sees new data as
            // soon as it is read from the game, whatever the game's rhythm (AMS2 about every 110 ms). The update rate of the main settings
            // sets how often the data is read; the samples of edit mode are redrawn at that rate only.
            _trackSampleInterval = TimeSpan.FromMilliseconds(1000.0 / OverlaySettings.GlobalRate);
            _trackTimer.Interval = TimeSpan.FromMilliseconds(16);
            _trackTimer.Start();
            TickTrackMap();
        }

        /// <summary>The data, or invented cars spread around the lap in edit mode without a session.</summary>
        private static StandingsSnapshot TrackMapSnapshot()
        {
            StandingsSnapshot snapshot = OverlayData.Current;
            return snapshot.HasData ? snapshot : TrackMapSample.Create(0).As(OverlayData.PreviewFeatures(), OverlayData.SelectedGame);
        }

        private static void TickTrackMap()
        {
            try
            {
                bool enabled = OverlaySettings.IsEnabled(OverlayData.TrackMapKey);
                StandingsSnapshot snapshot = OverlayData.Current;
                bool inGame = snapshot.HasData
                    && (!OverlaySettings.OnlyWhenGameInFront || GameFocus.IsGameInFront(snapshot.Game))
                    && (OverlaySettings.ShowInReplays || !snapshot.IsReplay)
                    && (OverlaySettings.ShowInGarage || !snapshot.IsInGarage);
                if (!enabled || !(_edit || inGame))
                {
                    if (_trackWindow != null && _trackWindow.IsVisible)
                    {
                        _trackWindow.Hide();
                    }

                    return;
                }

                if (_trackWindow == null)
                {
                    TrackMapHtmlView html = new TrackMapHtmlView();
                    _trackView = html;
                    _trackWindow = new OverlayWindow(OverlayData.TrackMapKey, "Track Map", TrackMapHtmlView.Page, html.DesignSize);
                    html.Attach(_trackWindow);

                    _trackWindow.SetEditMode(_edit);
                    _trackWindow.SetFixedSize(_trackView.DesignSize);
                    _trackView.DesignSizeChanged += FitTrackWindow;
                    // the size is the length of the line: both edges change it
                    _trackWindow.WidthDragging += factor => TrackMapDragging(factor, !_trackView.IsTrack && (_trackView.Ring || !_trackView.Vertical));
                    _trackWindow.WidthDragged += TrackMapDragged;
                    _trackWindow.HeightDragging += height =>
                    {
                        if (_trackHeightAtStart <= 0)
                        {
                            _trackHeightAtStart = _trackWindow.Height;
                        }

                        TrackMapDragging(height / Math.Max(1, _trackHeightAtStart), !_trackView.IsTrack && (_trackView.Ring || _trackView.Vertical));
                    };
                    _trackWindow.HeightDragged += height => TrackMapDragged();
                    // the corners: the move along the line counts (ring and track: the move along the diagonal)
                    _trackWindow.CornerDragging += (pulled, start) =>
                    {
                        bool line = !_trackView.IsTrack && !_trackView.Ring;
                        double factor = !line ? CornerFactor(pulled, start)
                            : _trackView.Vertical ? pulled.Height / Math.Max(1, start.Height) : pulled.Width / Math.Max(1, start.Width);
                        TrackMapDragging(factor, !_trackView.IsTrack);
                    };
                    _trackWindow.CornerDragged += TrackMapDragged;
                    _trackWindow.CornerReset += () =>
                    {
                        OverlaySettings.RestoreSize(OverlayData.TrackMapKey, _sizesAtEdit);
                        _trackWindow.SetFixedSize(_trackView.DesignSize);
                    };
                }

                bool fresh = snapshot.HasData ? snapshot.Sequence != _trackSeenSequence : DateTime.UtcNow >= _trackNextSample;
                if (!fresh && _trackWindow.IsVisible)
                {
                    // no new standings, but the cars' places are read on every SimHub update (the view skips what it saw)
                    _trackView.UpdatePositions(OverlayData.Positions);
                    return;
                }

                _trackSeenSequence = snapshot.HasData ? snapshot.Sequence : -1;
                _trackNextSample = DateTime.UtcNow + _trackSampleInterval;
                StandingsSnapshot trackSnapshot = TrackMapSnapshot();
                _trackView.Update(trackSnapshot);
                _trackView.UpdatePositions(OverlayData.Positions);
                _trackView.TalkingCarIdx = trackSnapshot.IsSample ? -1 : trackSnapshot.RadioCarIdx;
                if (!_trackWindow.IsVisible)
                {
                    _trackWindow.Show();
                }
            }
            catch (Exception ex)
            {
                _trackTimer.Stop();
                PluginLog.Info("Track Map stopped: " + ex);
            }
        }

        /// <summary>
        /// Gives the window the size of the map when it changes by itself (another track, other options). It grows away from the
        /// nearer screen edge: a map on the right half keeps its right edge, one in the lower half its bottom edge.
        /// </summary>
        private static void FitTrackWindow()
        {
            Size size = _trackView.DesignSize;
            double left = _trackWindow.Left;
            double top = _trackWindow.Top;
            double width = _trackWindow.Width;
            double height = _trackWindow.Height;
            if (_placing || _screensTimer.IsEnabled || !_trackWindow.IsVisible || double.IsNaN(left) || double.IsNaN(width) || double.IsNaN(height))
            {
                _trackWindow.SetFixedSize(size);
                return;
            }

            IntPtr handle = new System.Windows.Interop.WindowInteropHelper(_trackWindow).Handle;
            System.Windows.Forms.Screen screen = handle == IntPtr.Zero ? System.Windows.Forms.Screen.PrimaryScreen : System.Windows.Forms.Screen.FromHandle(handle);
            DpiScale dpi = System.Windows.Media.VisualTreeHelper.GetDpi(_trackWindow);
            Rect area = new Rect(screen.Bounds.Left / dpi.DpiScaleX, screen.Bounds.Top / dpi.DpiScaleY, screen.Bounds.Width / dpi.DpiScaleX, screen.Bounds.Height / dpi.DpiScaleY);
            bool right = left + width / 2 > area.Left + area.Width / 2;
            bool bottom = top + height / 2 > area.Top + area.Height / 2;
            _trackWindow.SetFixedSize(size);
            // the kept edge stays on the screen: a window that reached past it would otherwise move onto the next screen
            if (right)
            {
                _trackWindow.Left = Math.Max(area.Left, Math.Min(left + width, area.Right) - size.Width);
            }

            if (bottom)
            {
                _trackWindow.Top = Math.Max(area.Top, Math.Min(top + height, area.Bottom) - size.Height);
            }

            if (right || bottom)
            {
                OverlaySettings.SetPlacement(OverlayData.TrackMapKey, OverlayScreens.Place(screen, area, new Rect(_trackWindow.Left, _trackWindow.Top, size.Width, size.Height)));
            }
        }

        private static int _trackLengthAtStart;
        private static double _trackExtentAtStart;      // the window size along the line when the pulling started
        private static double _trackHeightAtStart;
        private static int _trackDragged;

        /// <summary>
        /// Pulling an edge of the window changes the length of the line in steps; saved when the edge is released. The edge along the
        /// line grows the length by what the window grows, the edge across it scales the length by the factor.
        /// </summary>
        private static void TrackMapDragging(double factor, bool alongTheLine)
        {
            TrackMapOptions current = TrackMapOptions.Load();
            if (_trackLengthAtStart <= 0)
            {
                _trackLengthAtStart = current.SizeOf(_trackView.SizeKey);
                System.Windows.Size size = _trackView.DesignSize;
                _trackExtentAtStart = !_trackView.IsTrack && _trackView.Vertical && !_trackView.Ring ? size.Height : size.Width;
            }

            double length = alongTheLine ? _trackLengthAtStart + (factor - 1) * _trackExtentAtStart : _trackLengthAtStart * factor;
            int rounded = TrackMapOptions.ClampSize(_trackView.SizeKey, (int)Math.Round(length));
            if (rounded == _trackDragged)
            {
                return;
            }

            _trackDragged = rounded;
            _trackView.ApplyOptions(current.WithSize(_trackView.SizeKey, rounded));
            _trackView.Update(TrackMapSnapshot());
            _trackWindow.SetFixedSize(_trackView.DesignSize);
        }

        private static void TrackMapDragged()
        {
            TrackMapOptions current = TrackMapOptions.Load();
            int length = _trackDragged > 0 ? _trackDragged : current.SizeOf(_trackView.SizeKey);
            _trackLengthAtStart = 0;
            _trackExtentAtStart = 0;
            _trackHeightAtStart = 0;
            _trackDragged = 0;
            TrackMapOptions.SetSize(_trackView.SizeKey, length);          // raises Changed: the window snaps to the saved size
            _trackWindow.SetFixedSize(_trackView.DesignSize);
        }

        private static void OnUi(Action action)
        {
            if (_dispatcher == null)
            {
                return;
            }

            if (_dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                _dispatcher.BeginInvoke(action);
            }
        }
    }
}
