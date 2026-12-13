using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BetterGroundWindow
{
    /// <summary>
    /// Key=value settings persisted to %APPDATA%\BetterGroundWindow\settings.txt.
    /// </summary>
    internal static class PluginSettings
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "BetterGroundWindow",
            "settings.txt");

        private static readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public const double DefaultTopDownRangeNm = 80;

        public const double MinTopDownRangeNm = 1;

        public const double MaxTopDownRangeNm = 500;

        /// <summary>VATNZ: the ground view shows on the main ASD at this range or closer.</summary>
        public const double VatnzGroundRangeNm = 50;

        /// <summary>
        /// Top-Down Mode works on the main ASD at this range or less (NM). Also caps
        /// how far from the screen centre airports load their ground maps.
        /// </summary>
        public static double TopDownRangeNm
        {
            // VATNZ: fixed so the ground view (top-down aircraft and ground maps) only shows at 50 NM or closer.
            get => VatnzGroundRangeNm;
            set
            {
                double clamped = Math.Max(MinTopDownRangeNm, Math.Min(MaxTopDownRangeNm, value));
                values[nameof(TopDownRangeNm)] = clamped.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Save();
            }
        }

        public static bool UnlimitedZoom
        {
            get => values.TryGetValue(nameof(UnlimitedZoom), out string v) && bool.TryParse(v, out bool b) && b;
            set
            {
                values[nameof(UnlimitedZoom)] = value.ToString();
                Save();
            }
        }

        /// <summary>Close other windows' drop-down menus when a vatSys window is activated (default on).</summary>
        public static bool AutoCloseMenus
        {
            get => !values.TryGetValue(nameof(AutoCloseMenus), out string v) || !bool.TryParse(v, out bool b) || b;
            set
            {
                values[nameof(AutoCloseMenus)] = value.ToString();
                Save();
            }
        }

        /// <summary>Easy Mode toggle key, or null if never customised.</summary>
        public static System.Windows.Forms.Keys? EasyModeHotkey
        {
            get => values.TryGetValue(nameof(EasyModeHotkey), out string v) && int.TryParse(v, out int k)
                ? (System.Windows.Forms.Keys)k
                : (System.Windows.Forms.Keys?)null;
            set
            {
                if (value == null)
                {
                    values.Remove(nameof(EasyModeHotkey));
                }
                else
                {
                    values[nameof(EasyModeHotkey)] = ((int)value.Value).ToString();
                }

                Save();
            }
        }

        public static void Load()
        {
            values.Clear();
            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0)
                    {
                        values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                }
            }
            catch (Exception)
            {
                // Fall back to defaults if the file can't be read.
            }
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, values.Select(kv => kv.Key + "=" + kv.Value));
            }
            catch (Exception)
            {
                // Settings are a convenience; ignore I/O failures.
            }
        }
    }
}
