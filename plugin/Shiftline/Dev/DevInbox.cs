#if DEBUG
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Developer tool (debug builds only): runs a job from a request file when SimHub starts, so the pictures can be made
    /// without anybody clicking in SimHub. Write PluginsData\Shiftline\dev-request.txt, then start SimHub:
    ///
    ///   gallery C:\some\folder                        saves the overlay pictures and messages there (as the button does)
    ///   quit                                         optional: closes SimHub when the job is done
    ///
    /// The request file is deleted before the job starts, so a job that fails never runs twice. The result is written
    /// to dev-result.txt in the target folder (first line "done" or "failed") and to the system log.
    /// </summary>
    internal static class DevInbox
    {
        private const int StartDelayMilliseconds = 20000;   // SimHub and the overlay windows settle first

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
                    _ = Application.Current.Dispatcher.BeginInvoke(new Action(async () => await RunAsync(folder, quit)));   // runs by itself
                }
            });
        }

        private static async Task RunAsync(string folder, bool quit)
        {
            string status;
            bool ok;
            try
            {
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
