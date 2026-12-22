#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Developer tool (debug builds only): runs a job from a request file when SimHub starts, so the pictures can be made
    /// without anybody clicking in SimHub. Write PluginsData\Shiftline\dev-request.txt, then start SimHub:
    ///
    ///   gallery C:\some\folder                        saves the overlay pictures and messages there (as the button does)
    ///   crash page                                   optional, before the gallery: ends the pages' processes of WebView2
    ///   crash browser                                the same for the whole browser; the log shows how the overlays come back
    ///   crash start                                  the whole browser, and the new one again while it starts
    ///   quit                                         optional: closes SimHub when the job is done
    ///
    /// The request file is deleted before the job starts, so a job that fails never runs twice. The result is written
    /// to dev-result.txt in the target folder (first line "done" or "failed") and to the system log.
    /// </summary>
    internal static class DevInbox
    {
        private const int StartDelayMilliseconds = 20000;   // SimHub and the overlay windows settle first

        private const int CrashWaitMilliseconds = 8000;     // the second restart in a row waits 2 s

        private static string RequestFile
        {
            get { return Path.Combine(ProfileStore.RootFolder, "dev-request.txt"); }
        }

        private static Shiftline _plugin;

        /// <summary>Called once from Shiftline.Init. Does nothing when there is no request file.</summary>
        public static void Start(Shiftline plugin)
        {
            _plugin = plugin;
            string folder = null;
            bool quit = false;
            List<string> crashes = new List<string>();
            try
            {
                if (!File.Exists(RequestFile))
                {
                    return;
                }

                string[] lines = File.ReadAllLines(RequestFile);
                File.Delete(RequestFile);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.StartsWith("gallery ", StringComparison.OrdinalIgnoreCase))
                    {
                        folder = line.Substring("gallery ".Length).Trim().Trim('"');
                    }
                    else if (line.StartsWith("crash ", StringComparison.OrdinalIgnoreCase))
                    {
                        crashes.Add(line.Substring("crash ".Length).Trim());
                    }
                    else if (line.Equals("quit", StringComparison.OrdinalIgnoreCase))
                    {
                        quit = true;
                    }
                }
            }
            catch (Exception ex)
            {
                PluginLog.Info("Dev inbox: reading the request failed: " + ex.Message);
                return;
            }

            if (string.IsNullOrEmpty(folder))
            {
                PluginLog.Info("Dev inbox: the request has no gallery line, nothing to do.");
                return;
            }

            PluginLog.Info("Dev inbox: gallery to " + folder + " in " + (StartDelayMilliseconds / 1000) + " s" + (quit ? ", then quit." : "."));
            Task.Run(async () =>
            {
                await Task.Delay(StartDelayMilliseconds).ConfigureAwait(false);
                if (Application.Current != null)
                {
                    _ = Application.Current.Dispatcher.BeginInvoke(new Action(async () => await RunAsync(folder, quit, crashes)));   // runs by itself
                }
            });
        }

        private static async Task RunAsync(string folder, bool quit, List<string> crashes)
        {
            string status;
            bool ok;
            try
            {
                if (crashes.Count > 0)
                {
                    await CrashAllAsync(crashes);
                }

                status = await GalleryExporter.RunTo(folder, true, true);
                ok = true;
            }
            catch (Exception ex)
            {
                status = ex.GetType().Name + ": " + ex.Message;
                ok = false;
            }

            PluginLog.Info("Dev inbox: " + (ok ? "done. " : "failed. ") + status);
            try
            {
                Directory.CreateDirectory(folder);
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(folder, "dev-result.txt"), (ok ? "done" : "failed") + "\n" + stamp + "\n" + status + "\n", new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                PluginLog.Info("Dev inbox: writing dev-result.txt failed: " + ex.Message);
            }

            if (quit && Application.Current != null)
            {
                Quit();
            }
        }

        /// <summary>Opens the overlays (edit mode) and the preview (off screen), then ends their browser as often as asked.</summary>
        private static async Task CrashAllAsync(List<string> crashes)
        {
            Decorator spot = new Decorator();
            Window window = new Window
            {
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                Left = -32000,
                Top = -32000,
                Width = 900,
                Height = 400,
                Content = spot,
            };
            bool edit = OverlayHost.EditMode;
            try
            {
                window.Show();
                HtmlPreview.Shared.MoveTo(spot);
                OverlayHost.SetEditMode(true);
                await Task.Delay(CrashWaitMilliseconds);
                foreach (string what in crashes)
                {
                    bool start = what.Equals("start", StringComparison.OrdinalIgnoreCase);
                    await CrashAsync(what);
                    if (start)
                    {
                        for (int i = 0; i < 200 && await CrashAsync(what) == 0; i++)
                        {
                            await Task.Delay(10);       // until the new browser process is there
                        }
                    }

                    await Task.Delay(CrashWaitMilliseconds);
                    PluginLog.Info("Dev inbox: after crash " + what + ": " + OverlayWindow.States() + "; preview "
                        + (HtmlPreview.Shared.IsReady ? "running" : "not running"));
                }
            }
            finally
            {
                OverlayHost.SetEditMode(edit);
                HtmlPreview.Shared.Release(spot);
                window.Close();
            }
        }

        /// <summary>Ends processes of the overlays' browser like a crash would ("page", else the whole browser).</summary>
        private static async Task<int> CrashAsync(string what)
        {
            bool page = what.Equals("page", StringComparison.OrdinalIgnoreCase);
            CoreWebView2ProcessKind kind = page ? CoreWebView2ProcessKind.Renderer : CoreWebView2ProcessKind.Browser;
            CoreWebView2Environment environment = await HtmlHost.Environment();
            int ended = 0;
            foreach (CoreWebView2ProcessInfo info in environment.GetProcessInfos())
            {
                if (info.Kind == kind)
                {
                    try
                    {
                        using (Process process = Process.GetProcessById(info.ProcessId))
                        {
                            process.Kill();
                            ended++;
                        }
                    }
                    catch (Exception)
                    {
                        // the one before, still on its way out
                    }
                }
            }

            if (ended > 0)
            {
                PluginLog.Info("Dev inbox: crash " + what + ", processes ended: " + ended);
            }

            return ended;
        }

        /// <summary>
        /// Ends SimHub. There is no clean way from a plugin: SimHub keeps its own exit in the tray menu, and with its setting
        /// "CloseInTray" (PluginsData\GlobalSimhubSettings.json, true on this PC) closing the main window only hides it.
        /// Application.Shutdown closed the window but left the process running (tried 2026-12-15). So this plugin stops
        /// itself the way SimHub would (End: overlay windows closed, settings saved), then the process is ended like
        /// Task Manager would. The other plugins are not stopped; the export only reads, so nothing of them is lost.
        /// </summary>
        private static void Quit()
        {
            PluginLog.Info("Dev inbox: ending SimHub as requested.");
            try
            {
                if (_plugin != null)
                {
                    _plugin.End(null);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Info("Dev inbox: stopping the plugin failed: " + ex.Message);
            }

            Environment.Exit(0);
        }
    }
}
#endif
