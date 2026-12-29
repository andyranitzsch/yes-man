using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace ClaudeGate
{
    internal static class AuditLog
    {
        private const long MaxBytes = 5L * 1024 * 1024;
        private const string MutexName = "Local\\ClaudeGateAudit";

        public static void Append(string home, Dictionary<string, object> entry)
        {
            try
            {
                Directory.CreateDirectory(home);
                string path = Path.Combine(home, "audit.jsonl");
                entry["ts"] = DateTime.UtcNow.ToString("o");
                string line = JsonUtil.ToCompact(entry) + "\n";

                Mutex mutex = null;
                bool owned = false;
                try
                {
                    mutex = new Mutex(false, MutexName);
                    try { owned = mutex.WaitOne(500); }
                    catch (AbandonedMutexException) { owned = true; }

                    RotateIfNeeded(path);
                    using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
                    {
                        writer.Write(line);
                    }
                }
                finally
                {
                    if (mutex != null)
                    {
                        if (owned) mutex.ReleaseMutex();
                        mutex.Dispose();
                    }
                }
            }
            catch
            {
                // Audit failures must never affect the hook decision.
            }
        }

        private static void RotateIfNeeded(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                var info = new FileInfo(path);
                if (info.Length <= MaxBytes) return;
                string rotated = path + ".1";
                if (File.Exists(rotated)) File.Delete(rotated);
                File.Move(path, rotated);
            }
            catch
            {
            }
        }

        public static List<string> ReadTailLines(string path, int maxLines)
        {
            var result = new List<string>();
            if (!File.Exists(path)) return result;
            var all = new List<string>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(fs, Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    all.Add(line);
                }
            }
            int start = Math.Max(0, all.Count - maxLines);
            for (int i = all.Count - 1; i >= start; i--) result.Add(all[i]);
            return result;
        }
    }
}
