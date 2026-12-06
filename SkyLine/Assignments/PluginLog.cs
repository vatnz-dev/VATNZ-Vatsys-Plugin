using System;
using System.IO;
using VatSys.SkyLineCommon;

namespace VatSys.SkyLineAssignmentsPlugin
{
    internal static class PluginLog
    {
        private const long MaxLogBytes = 512 * 1024;
        private static readonly object Sync = new object();
        private static readonly string Path = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "vatSys Files",
            "Profiles",
            "New Zealand",
            "Plugins",
            "VatSys.SkyLineAssignmentsPlugin.log");

        public static bool DebugEnabled { get; private set; } = SkyLinePluginSettings.Load().loggingEnabled;

        public static void SetDebugEnabled(bool enabled)
        {
            lock (Sync)
            {
                DebugEnabled = enabled;
                SkyLinePluginSettings.SetLoggingEnabled(enabled);
            }
        }

        public static void Write(string message)
        {
            try
            {
                if (!DebugEnabled && !ShouldWriteByDefault(message))
                {
                    return;
                }

                lock (Sync)
                {
                    RotateIfNeeded();
                    File.AppendAllText(Path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + message + Environment.NewLine);
                }
            }
            catch
            {
            }
        }

        private static bool ShouldWriteByDefault(string message)
        {
            if (String.IsNullOrWhiteSpace(message))
            {
                return false;
            }

            return message.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("exception", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void RotateIfNeeded()
        {
            var file = new FileInfo(Path);
            if (!file.Exists || file.Length <= MaxLogBytes)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                File.Copy(Path, Path + ".1", true);
                File.WriteAllText(
                    Path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ")
                        + "Log rotated after exceeding "
                        + MaxLogBytes.ToString()
                        + " bytes; previous log copied to .1."
                        + Environment.NewLine);
            }
            catch
            {
            }
        }
    }
}
