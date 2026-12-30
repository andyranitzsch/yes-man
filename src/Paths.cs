using System;
using System.IO;
using System.Text;

namespace ClaudeGate
{
    internal static class Paths
    {
        public static string HomeDir
        {
            get
            {
                string overridden = Environment.GetEnvironmentVariable("CLAUDE_GATE_HOME");
                if (!string.IsNullOrEmpty(overridden)) return overridden;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ClaudeGate");
            }
        }

        public static string SettingsPath { get { return Path.Combine(HomeDir, "settings.json"); } }
        public static string LogPath { get { return Path.Combine(HomeDir, "activity.log"); } }

        public static void EnsureHome()
        {
            Directory.CreateDirectory(HomeDir);
        }

        public static void AtomicWrite(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = path + ".tmp-" + System.Diagnostics.Process.GetCurrentProcess().Id;
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        public static bool DryRun
        {
            get { return Environment.GetEnvironmentVariable("CLAUDE_GATE_DRY_RUN") == "1"; }
        }
    }
}

