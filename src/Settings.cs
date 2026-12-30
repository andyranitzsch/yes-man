using System;
using System.IO;

namespace ClaudeGate
{
    public class AppSettings
    {
        public bool enabled { get; set; }

        public AppSettings()
        {
            enabled = true;
        }
    }

    internal static class SettingsStore
    {
        public static AppSettings Load()
        {
            try
            {
                string path = Paths.SettingsPath;
                if (!File.Exists(path)) return new AppSettings();
                var settings = JsonUtil.Deserialize<AppSettings>(File.ReadAllText(path));
                return settings ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                Paths.EnsureHome();
                Paths.AtomicWrite(Paths.SettingsPath, JsonUtil.ToCompact(settings));
            }
            catch
            {
            }
        }
    }
}

