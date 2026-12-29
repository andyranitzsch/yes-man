using System;
using System.Collections.Generic;
using System.IO;

namespace ClaudeGate
{
    /// <summary>
    /// Manages ClaudeGate's own entry in Claude Code's user settings hooks.PermissionRequest.
    /// Only entries whose command points at ClaudeGate.exe are touched. A backup of the
    /// previous settings.json is kept beside the file.
    /// </summary>
    internal static class HookInstaller
    {
        private const string ExeName = "ClaudeGate.exe";

        public static bool IsInstalled()
        {
            try
            {
                string path = Paths.ClaudeSettingsPath;
                if (!File.Exists(path)) return false;
                var root = JsonUtil.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
                if (root == null) return false;
                var hooks = GetDict(root, "hooks");
                if (hooks == null) return false;
                var groups = ToList(hooks.ContainsKey("PermissionRequest") ? hooks["PermissionRequest"] : null);
                foreach (var groupObj in groups)
                {
                    var group = groupObj as Dictionary<string, object>;
                    if (group == null) continue;
                    var hookList = ToList(group.ContainsKey("hooks") ? group["hooks"] : null);
                    foreach (var hookObj in hookList)
                    {
                        var hook = hookObj as Dictionary<string, object>;
                        if (hook != null && IsOurHook(hook)) return true;
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static void Install(string exePath)
        {
            string path = Paths.ClaudeSettingsPath;
            Dictionary<string, object> root = LoadRoot(path);
            var hooks = GetDict(root, "hooks");
            if (hooks == null)
            {
                hooks = new Dictionary<string, object>();
                root["hooks"] = hooks;
            }

            var groups = ToList(hooks.ContainsKey("PermissionRequest") ? hooks["PermissionRequest"] : null);
            RemoveOurs(groups);

            var hookDef = new Dictionary<string, object>();
            hookDef["type"] = "command";
            hookDef["command"] = exePath;
            hookDef["args"] = new object[] { "hook" };
            hookDef["timeout"] = 5;

            var groupDef = new Dictionary<string, object>();
            groupDef["matcher"] = "*";
            groupDef["hooks"] = new object[] { hookDef };
            groups.Add(groupDef);
            hooks["PermissionRequest"] = groups.ToArray();

            SaveRoot(path, root);
        }

        public static void Uninstall()
        {
            string path = Paths.ClaudeSettingsPath;
            if (!File.Exists(path)) return;
            Dictionary<string, object> root = LoadRoot(path);
            var hooks = GetDict(root, "hooks");
            if (hooks == null) return;
            if (!hooks.ContainsKey("PermissionRequest")) return;
            var groups = ToList(hooks["PermissionRequest"]);
            RemoveOurs(groups);
            if (groups.Count == 0) hooks.Remove("PermissionRequest");
            else hooks["PermissionRequest"] = groups.ToArray();
            SaveRoot(path, root);
        }

        private static void RemoveOurs(List<object> groups)
        {
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                var group = groups[i] as Dictionary<string, object>;
                if (group == null) continue;
                var hookList = ToList(group.ContainsKey("hooks") ? group["hooks"] : null);
                bool changed = false;
                for (int j = hookList.Count - 1; j >= 0; j--)
                {
                    var hook = hookList[j] as Dictionary<string, object>;
                    if (hook != null && IsOurHook(hook))
                    {
                        hookList.RemoveAt(j);
                        changed = true;
                    }
                }
                if (!changed) continue;
                if (hookList.Count == 0) groups.RemoveAt(i);
                else group["hooks"] = hookList.ToArray();
            }
        }

        private static bool IsOurHook(Dictionary<string, object> hook)
        {
            string command = Engine.GetString(hook, "command");
            if (string.IsNullOrEmpty(command)) return false;
            try
            {
                string trimmed = command.Trim().Trim('"');
                return Path.GetFileName(trimmed).Equals(ExeName, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static Dictionary<string, object> LoadRoot(string path)
        {
            if (!File.Exists(path)) return new Dictionary<string, object>();
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, object>();
            var root = JsonUtil.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("Claude settings.json is not a JSON object");
            return root;
        }

        private static void SaveRoot(string path, Dictionary<string, object> root)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(path))
            {
                File.Copy(path, path + ".claudegate.bak", true);
            }
            Paths.AtomicWrite(path, JsonUtil.ToPretty(root));
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            if (parent == null || !parent.ContainsKey(key)) return null;
            return parent[key] as Dictionary<string, object>;
        }

        private static List<object> ToList(object value)
        {
            var list = new List<object>();
            if (value == null) return list;
            var enumerable = value as System.Collections.IEnumerable;
            if (enumerable == null || value is string) return list;
            foreach (var item in enumerable) list.Add(item);
            return list;
        }
    }
}
