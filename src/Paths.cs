using System;
using System.IO;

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

        public static string PolicyPath { get { return Path.Combine(HomeDir, "policy.json"); } }
        public static string AuditPath { get { return Path.Combine(HomeDir, "audit.jsonl"); } }
        public static string HeartbeatPath { get { return Path.Combine(HomeDir, "heartbeat"); } }

        public static string ClaudeSettingsPath
        {
            get
            {
                string overridden = Environment.GetEnvironmentVariable("CLAUDE_GATE_CLAUDE_SETTINGS");
                if (!string.IsNullOrEmpty(overridden)) return overridden;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".claude",
                    "settings.json");
            }
        }

        public static void EnsureHome()
        {
            Directory.CreateDirectory(HomeDir);
        }

        public static void AtomicWrite(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = path + ".tmp-" + System.Diagnostics.Process.GetCurrentProcess().Id;
            File.WriteAllText(temp, content, new System.Text.UTF8Encoding(false));
            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }
    }
}
