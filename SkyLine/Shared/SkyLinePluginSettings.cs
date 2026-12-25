using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace VatSys.SkyLineCommon
{
    [DataContract]
    internal sealed class SkyLinePluginSettings
    {
        private const string FileName = "VatSys.SkyLineControlAddon.json";

        [DataMember(Name = "loggingEnabled")]
        public bool loggingEnabled { get; set; }

        [DataMember(Name = "controlMode")]
        public string controlMode { get; set; }

        public static SkyLinePluginSettings Load()
        {
            try
            {
                string path = GetPath();
                if (!File.Exists(path))
                {
                    return CreateDefault();
                }

                string json = File.ReadAllText(path);
                var serializer = new DataContractJsonSerializer(typeof(SkyLinePluginSettings));
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    SkyLinePluginSettings settings = serializer.ReadObject(stream) as SkyLinePluginSettings;
                    return settings ?? CreateDefault();
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLine settings load failed: " + ex);
                return CreateDefault();
            }
        }

        public static void SetLoggingEnabled(bool enabled)
        {
            SkyLinePluginSettings settings = Load();
            settings.loggingEnabled = enabled;
            Save(settings);
        }

        public static void SetControlMode(string mode)
        {
            SkyLinePluginSettings settings = Load();
            settings.controlMode = mode;
            Save(settings);
        }

        private static SkyLinePluginSettings CreateDefault()
        {
            return new SkyLinePluginSettings
            {
                loggingEnabled = false,
                controlMode = "classic"
            };
        }

        private static void Save(SkyLinePluginSettings settings)
        {
            try
            {
                string path = GetPath();
                string directory = System.IO.Path.GetDirectoryName(path);
                if (!String.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var serializer = new DataContractJsonSerializer(typeof(SkyLinePluginSettings));
                using (var stream = new MemoryStream())
                {
                    serializer.WriteObject(stream, settings);
                    File.WriteAllText(path, Encoding.UTF8.GetString(stream.ToArray()));
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLine settings save failed: " + ex);
            }
        }

        private static string GetPath()
        {
            string assemblyPath = Assembly.GetExecutingAssembly().Location;
            string directory = System.IO.Path.GetDirectoryName(assemblyPath);
            if (String.IsNullOrWhiteSpace(directory))
            {
                directory = AppDomain.CurrentDomain.BaseDirectory;
            }

            return System.IO.Path.Combine(directory, FileName);
        }
    }
}
