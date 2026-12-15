#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Developer tool (debug builds only): saves pictures of the overlays, made from the invented sample data, into a folder.
    /// They are meant for the README and the GitHub page. Started from the button on the overlay settings page.
    /// </summary>
    internal static class GalleryExporter
    {
        private static string FolderFile
        {
            get { return Path.Combine(ProfileStore.RootFolder, "gallery-folder.txt"); }
        }

        /// <summary>Asks for a folder and saves all pictures. Returns a line for the status text of the page. Call on the UI thread.</summary>
        public static async Task<string> Run(bool transparent, bool dark)
        {
            if (!transparent && !dark)
            {
                return "Choose at least one background.";
            }

            string folder = ChooseFolder();
            if (folder == null)
            {
                return "Cancelled.";
            }

            return await RunTo(folder, transparent, dark);
        }

        /// <summary>Saves all pictures and their messages into the given folder, without asking. Used by the button and by
        /// DevInbox. Returns a line for the status text. Call on the UI thread.</summary>
        public static async Task<string> RunTo(string folder, bool transparent, bool dark)
        {
            Directory.CreateDirectory(folder);
            int saved = 0;
            List<string> failed = new List<string>();
            foreach (GalleryVariant variant in GalleryVariants.All())
            {
                GalleryRenderer.Picture picture;
                try
                {
                    picture = await GalleryRenderer.CaptureAsync(variant);
                }
                catch (Exception ex)
                {
                    string message = variant.Name + ": " + ex.Message;
                    failed.Add(message);
                    PluginLog.Info("Gallery: " + message);
                    continue;
                }

                try
                {
                    SaveMessages(picture, Path.Combine(folder, "messages", variant.Name + ".json"));
                }
                catch (Exception ex)
                {
                    string message = variant.Name + " (messages): " + ex.Message;
                    failed.Add(message);
                    PluginLog.Info("Gallery: " + message);
                }

                foreach (bool onDark in new[] { false, true })
                {
                    if (onDark ? !dark : !transparent)
                    {
                        continue;
                    }

                    try
                    {
                        BitmapSource image = GalleryRenderer.Render(picture, onDark);
                        GalleryRenderer.SavePng(image, Path.Combine(folder, variant.Name + (onDark ? "-dark" : "-transparent") + ".png"));
                        saved++;
                    }
                    catch (Exception ex)
                    {
                        string message = variant.Name + (onDark ? " (dark)" : " (transparent)") + ": " + ex.Message;
                        failed.Add(message);
                        PluginLog.Info("Gallery: " + message);
                    }
                }
            }

            StringBuilder text = new StringBuilder("Saved " + saved + " images to " + folder + ".");
            if (failed.Count > 0)
            {
                text.Append(" " + failed.Count + " failed, see the system log. First: " + failed[0]);
            }

            return text.ToString();
        }

        /// <summary>
        /// Writes the page, the design size and the recorded messages of a picture as one JSON file, for
        /// Dev/overlay-replay.js: it plays them into the page in a normal browser, so changes to the HTML, CSS and
        /// JavaScript of an overlay can be looked at without building. The messages are JSON already and are written as they are.
        /// </summary>
        private static void SaveMessages(GalleryRenderer.Picture picture, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            StringBuilder json = new StringBuilder();
            json.Append("{\n  \"page\": \"").Append(picture.Page).Append("\",\n");
            json.Append("  \"width\": ").Append(Math.Ceiling(picture.Size.Width).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
            json.Append("  \"height\": ").Append(Math.Ceiling(picture.Size.Height).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
            json.Append("  \"messages\": [\n");
            for (int i = 0; i < picture.Messages.Count; i++)
            {
                json.Append("    ").Append(picture.Messages[i]).Append(i < picture.Messages.Count - 1 ? ",\n" : "\n");
            }

            json.Append("  ]\n}\n");
            File.WriteAllText(path, json.ToString(), new UTF8Encoding(false));
        }

        /// <summary>The folder dialog, starting where the last run saved. Null when cancelled.</summary>
        internal static string ChooseFolder()
        {
            string start = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            try
            {
                if (File.Exists(FolderFile))
                {
                    string last = File.ReadAllText(FolderFile).Trim();
                    if (Directory.Exists(last))
                    {
                        start = last;
                    }
                }
            }
            catch (Exception)
            {
                // the remembered folder is a convenience only
            }

            using (System.Windows.Forms.FolderBrowserDialog dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "Folder for the overlay images";
                dialog.SelectedPath = start;
                dialog.ShowNewFolderButton = true;
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                {
                    return null;
                }

                try
                {
                    File.WriteAllText(FolderFile, dialog.SelectedPath);
                }
                catch (Exception)
                {
                    // see above
                }

                return dialog.SelectedPath;
            }
        }
    }
}
#endif
