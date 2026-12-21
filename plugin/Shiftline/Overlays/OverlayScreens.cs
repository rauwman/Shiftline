using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Finds the screen an overlay was placed on. Windows may hand out the names (DISPLAY1, DISPLAY2 ...) anew at every start,
    /// so a place also keeps the id of the monitor (model and serial number, not the connector), and whether it was the main
    /// screen. The ids of all connected monitors together name the setup, and every setup has its own layout.
    /// </summary>
    internal static class OverlayScreens
    {
        private const uint GetDeviceInterfaceName = 0x1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice info, uint flags);

        private static readonly object Gate = new object();
        private static Dictionary<string, string> _ids;

        /// <summary>Forgets the monitors that were read (after Windows reported a change of the screens).</summary>
        internal static void Refresh()
        {
            lock (Gate)
            {
                _ids = null;
            }
        }

        /// <summary>The connected monitors as one text, whatever their order, names and arrangement; empty when none is known.</summary>
        internal static string Setup()
        {
            return string.Join("|", Ids().Values.Where(id => id.Length > 0).OrderBy(id => id, StringComparer.Ordinal));
        }

        /// <summary>The id of the monitor behind a screen name; empty when Windows gives none.</summary>
        internal static string IdOf(string deviceName)
        {
            string id;
            return Ids().TryGetValue(deviceName, out id) ? id : string.Empty;
        }

        private static Dictionary<string, string> Ids()
        {
            lock (Gate)
            {
                if (_ids != null)
                {
                    return _ids;
                }

                Dictionary<string, string> paths = Forms.Screen.AllScreens.Select(s => s.DeviceName).Distinct().ToDictionary(name => name, PathOf);
                Dictionary<string, string> ids = paths.ToDictionary(pair => pair.Key, pair => MonitorId(pair.Value, SerialOf(pair.Value)));

                // two monitors that report the same serial number are told apart by their connectors
                foreach (string name in ids.GroupBy(pair => pair.Value).Where(same => same.Count() > 1).SelectMany(same => same.Select(pair => pair.Key)).ToList())
                {
                    ids[name] = MonitorId(paths[name], null);
                }

                _ids = ids;
                return ids;
            }
        }

        /// <summary>Such as "\\?\DISPLAY#GBT273C#5&amp;350dd95c&amp;0&amp;UID4352#{...}": the model, then the connector.</summary>
        private static string PathOf(string deviceName)
        {
            DisplayDevice info = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
            return EnumDisplayDevices(deviceName, 0, ref info, GetDeviceInterfaceName) ? info.DeviceId ?? string.Empty : string.Empty;
        }

        /// <summary>The model with a check value of the serial number, or with the connector when the monitor gives no serial number.</summary>
        internal static string MonitorId(string path, string serial)
        {
            string[] parts = path.Split('#');
            if (parts.Length < 3)
            {
                return path;
            }

            if (string.IsNullOrEmpty(serial))
            {
                return parts[1] + "@" + parts[2];
            }

            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(parts[1] + "/" + serial));
                return parts[1] + "-" + BitConverter.ToString(hash, 0, 6).Replace("-", string.Empty);
            }
        }

        /// <summary>The serial number the monitor reports about itself (its EDID, kept by Windows in the registry), or null.</summary>
        private static string SerialOf(string path)
        {
            string[] parts = path.Split('#');
            if (parts.Length < 3)
            {
                return null;
            }

            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\DISPLAY\\" + parts[1] + "\\" + parts[2] + "\\Device Parameters"))
                {
                    return key == null ? null : SerialIn(key.GetValue("EDID") as byte[]);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Info("Overlay screens: the monitor data could not be read: " + ex.Message);
                return null;
            }
        }

        /// <summary>The serial number in an EDID: the number in the header and the text in a descriptor; null when both are empty.</summary>
        internal static string SerialIn(byte[] edid)
        {
            if (edid == null || edid.Length < 128)
            {
                return null;
            }

            uint number = BitConverter.ToUInt32(edid, 12);
            string text = string.Empty;
            for (int at = 54; at <= 108; at += 18)
            {
                // a descriptor that starts with 0, 0, 0, FF holds the serial number as text (up to 13 characters)
                if (edid[at] == 0 && edid[at + 1] == 0 && edid[at + 2] == 0 && edid[at + 3] == 0xFF)
                {
                    text = Encoding.ASCII.GetString(edid, at + 5, 13).Split('\n')[0].Trim('\0', ' ');
                }
            }

            // 0 and 01010101 are the usual fillers of makers that give no number
            bool filler = number == 0 || number == 0x01010101;
            bool emptyText = text.Trim('0').Length == 0;
            return filler && emptyText ? null : (filler ? string.Empty : number.ToString("X8")) + "/" + (emptyText ? string.Empty : text);
        }

        /// <summary>
        /// The screen of a saved place: the same monitor; else the main screen when it was on the main screen; else (places
        /// saved before the id was kept) the screen with the same name. Null when it is gone.
        /// </summary>
        internal static Forms.Screen Find(OverlayPlacement placement)
        {
            Forms.Screen[] screens = Forms.Screen.AllScreens;
            Forms.Screen found = string.IsNullOrEmpty(placement.ScreenId)
                ? null
                : screens.FirstOrDefault(s => string.Equals(IdOf(s.DeviceName), placement.ScreenId, StringComparison.OrdinalIgnoreCase));
            if (found == null && placement.MainScreen)
            {
                found = Forms.Screen.PrimaryScreen;
            }

            return found ?? screens.FirstOrDefault(s => s.DeviceName == placement.Screen);
        }

        /// <summary>The place of a window on a screen, ready to be saved (both rectangles in the same units).</summary>
        internal static OverlayPlacement Place(Forms.Screen screen, Rect area, Rect window)
        {
            return new OverlayPlacement
            {
                Screen = screen.DeviceName,
                ScreenId = IdOf(screen.DeviceName),
                MainScreen = screen.Primary,
                X = (window.Left - area.Left) / area.Width,
                Y = (window.Top - area.Top) / area.Height,
                W = window.Width / area.Width,
                H = window.Height / area.Height
            };
        }
    }
}
