using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace ClaudeGate
{
    public class Rule
    {
        public bool enabled { get; set; }
        public string id { get; set; }
        public string tool { get; set; }
        public string pattern { get; set; }
        public string note { get; set; }

        public Rule()
        {
            enabled = true;
            id = "";
            tool = "";
            pattern = "";
            note = "";
        }

        public Rule(bool enabled, string id, string tool, string pattern, string note)
        {
            this.enabled = enabled;
            this.id = id ?? "";
            this.tool = tool ?? "";
            this.pattern = pattern ?? "";
            this.note = note ?? "";
        }
    }

    public class Policy
    {
        public int version { get; set; }
        public bool enabled { get; set; }
        public bool paused { get; set; }
        public bool dryRun { get; set; }
        public List<Rule> rules { get; set; }

        public Policy()
        {
            version = 1;
            enabled = false;
            paused = false;
            dryRun = true;
            rules = new List<Rule>();
        }

        public static Policy CreateDefault()
        {
            var policy = new Policy();
            policy.rules.Add(new Rule(true, "git-read",
                "Bash",
                @"^git (status|diff|log|branch|show|rev-parse)(\s|$)",
                "Read-only git inspection commands (simple commands only)"));
            policy.rules.Add(new Rule(true, "npm-check",
                "Bash",
                @"^npm (test|run lint|run build|run typecheck)(\s|$)",
                "Local npm test/lint/build scripts (simple commands only)"));
            policy.rules.Add(new Rule(true, "workspace-files",
                "Read|Edit|Write",
                @"^.+$",
                "Files inside the session workspace; built-in deny paths still apply"));
            return policy;
        }
    }

    internal static class PolicyStore
    {
        public static Policy LoadOrCreate()
        {
            Paths.EnsureHome();
            string path = Paths.PolicyPath;
            if (!File.Exists(path))
            {
                Policy defaults = Policy.CreateDefault();
                Save(defaults);
                return defaults;
            }
            return Load(path);
        }

        public static Policy Load(string path)
        {
            string json = File.ReadAllText(path);
            Policy policy;
            try
            {
                policy = JsonUtil.Deserialize<Policy>(json);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("policy.json is not valid: " + ex.Message, ex);
            }
            if (policy == null) throw new InvalidDataException("policy.json is not a JSON object");
            if (policy.rules == null) policy.rules = new List<Rule>();
            for (int i = 0; i < policy.rules.Count; i++)
            {
                if (policy.rules[i] == null) policy.rules[i] = new Rule();
            }
            return policy;
        }

        public static void Save(Policy policy)
        {
            Paths.EnsureHome();
            Paths.AtomicWrite(Paths.PolicyPath, JsonUtil.ToPretty(policy));
        }
    }

    internal class Evaluation
    {
        public bool Matched;
        public string Rule;
        public string Subject;
        public string Reason;
    }

    internal static class Engine
    {
        private static readonly HashSet<string> NeverAllow = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AskUserQuestion",
            "ExitPlanMode",
            "EnterPlanMode"
        };

        private static readonly HashSet<string> FileTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Read", "Write", "Edit", "MultiEdit", "NotebookEdit"
        };

        private static readonly HashSet<string> WriteFileTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Write", "Edit", "MultiEdit", "NotebookEdit"
        };

        private static readonly string[] BashDenyPatterns = new string[]
        {
            @"\brm\b", @"\bdel\b", @"\berase\b", @"\brd\b", @"\brmdir\b", @"\bformat\b",
            @"\bmkfs\b", @"\bsudo\b", @"\bshutdown\b", @"\breboot\b", @"\breg\s+delete\b",
            @"\bgit\s+push\b", @"\bgit\s+reset\b", @"\bgit\s+clean\b", @"\bgit\s+checkout\b",
            @"\b(curl|wget|Invoke-WebRequest|iwr)\b", @"\b(npm|pnpm|yarn)\s+publish\b",
            @"\b(eval|exec|iex|Invoke-Expression)\b", @"\bRemove-Item\b",
            @"\bSet-ExecutionPolicy\b", @"\bicacls\b", @"\btakeown\b"
        };

        private static readonly Regex BashDeny = new Regex(
            string.Join("|", BashDenyPatterns),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex FileDenyAll = new Regex(
            @"(^|/)\.env($|\.)|(^|/)\.git(/|$)|(^|/)\.ssh(/|$)|\.(pem|key|pfx|p12)$|(^|/)(id_rsa|id_ed25519|credentials\.json|\.credentials\.json|\.npmrc|\.netrc)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex FileDenyWrite = new Regex(
            @"(^|/)\.claude(/|$)|(^|/)\.orca(/|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static Evaluation Match(Policy policy, Dictionary<string, object> input)
        {
            var result = new Evaluation();
            string tool = GetString(input, "tool_name");
            if (string.IsNullOrEmpty(tool))
            {
                result.Reason = "missing-tool";
                return result;
            }
            if (NeverAllow.Contains(tool))
            {
                result.Reason = "never-allow-tool";
                return result;
            }

            var toolInput = input.ContainsKey("tool_input")
                ? input["tool_input"] as Dictionary<string, object>
                : null;
            if (toolInput == null)
            {
                result.Reason = "missing-tool-input";
                return result;
            }

            string subject;
            string reason;
            if (!BuildSubject(tool, toolInput, input, out subject, out reason))
            {
                result.Reason = reason;
                return result;
            }
            result.Subject = subject;

            if (policy.rules != null)
            {
                foreach (var rule in policy.rules)
                {
                    if (rule == null || !rule.enabled) continue;
                    if (string.IsNullOrEmpty(rule.tool) || string.IsNullOrEmpty(rule.pattern)) continue;
                    if (!ToolMatches(rule.tool, tool)) continue;
                    if (!RegexMatches(rule.pattern, subject)) continue;
                    result.Matched = true;
                    result.Rule = string.IsNullOrEmpty(rule.id) ? rule.tool : rule.id;
                    result.Reason = "rule-matched";
                    return result;
                }
            }
            result.Reason = "no-rule";
            return result;
        }

        private static bool BuildSubject(
            string tool,
            Dictionary<string, object> toolInput,
            Dictionary<string, object> input,
            out string subject,
            out string reason)
        {
            subject = null;
            reason = "";

            if (tool.Equals("Bash", StringComparison.OrdinalIgnoreCase))
            {
                string command = GetString(toolInput, "command");
                if (command == null)
                {
                    reason = "missing-command";
                    return false;
                }
                string trimmed = command.Trim();
                if (trimmed.Length == 0 || trimmed.Length > 4000)
                {
                    reason = "empty-or-too-long";
                    return false;
                }
                // Only simple commands are eligible. Anything with shell composition or
                // substitution is left for Claude's normal prompt.
                const string meta = ";&|<>`$(){}\r\n";
                for (int i = 0; i < trimmed.Length; i++)
                {
                    if (meta.IndexOf(trimmed[i]) >= 0)
                    {
                        reason = "shell-metacharacter";
                        return false;
                    }
                }
                if (BashDeny.IsMatch(trimmed))
                {
                    reason = "builtin-deny";
                    return false;
                }
                subject = trimmed;
                return true;
            }

            if (FileTools.Contains(tool))
            {
                string filePath = GetString(toolInput, "file_path");
                if (filePath == null) filePath = GetString(toolInput, "notebook_path");
                if (string.IsNullOrEmpty(filePath))
                {
                    reason = "missing-file-path";
                    return false;
                }
                string cwd = GetString(input, "cwd");
                if (string.IsNullOrEmpty(cwd))
                {
                    reason = "missing-cwd";
                    return false;
                }
                string root;
                string full;
                try
                {
                    root = Path.GetFullPath(cwd).TrimEnd('\\');
                    string combined = Path.IsPathRooted(filePath) ? filePath : Path.Combine(root, filePath);
                    full = Path.GetFullPath(combined);
                }
                catch
                {
                    reason = "invalid-path";
                    return false;
                }
                if (!IsInside(root, full))
                {
                    reason = "outside-workspace";
                    return false;
                }
                if (HasReparseEscape(root, full))
                {
                    reason = "reparse-point";
                    return false;
                }
                string relative = full.Substring(root.Length).TrimStart('\\').Replace('\\', '/');
                if (relative.Length == 0) relative = ".";
                if (FileDenyAll.IsMatch(relative) ||
                    (WriteFileTools.Contains(tool) && FileDenyWrite.IsMatch(relative)))
                {
                    reason = "builtin-deny";
                    return false;
                }
                subject = relative;
                return true;
            }

            subject = JsonUtil.ToCompact(toolInput);
            if (subject.Length > 4000)
            {
                reason = "input-too-long";
                return false;
            }
            return true;
        }

        private static bool IsInside(string root, string full)
        {
            if (full.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
            return full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasReparseEscape(string root, string full)
        {
            try
            {
                string relative = full.Substring(root.Length).TrimStart('\\');
                if (relative.Length == 0) return false;
                string current = root;
                string[] parts = relative.Split('\\');
                for (int i = 0; i < parts.Length; i++)
                {
                    current = Path.Combine(current, parts[i]);
                    if (File.Exists(current) || Directory.Exists(current))
                    {
                        FileAttributes attrs = File.GetAttributes(current);
                        if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
                    }
                }
            }
            catch
            {
                return true;
            }
            return false;
        }

        private static bool ToolMatches(string ruleTool, string actualTool)
        {
            string[] parts = ruleTool.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Trim().Equals(actualTool, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool RegexMatches(string pattern, string subject)
        {
            try
            {
                var regex = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
                return regex.IsMatch(subject);
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        public static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            return dict[key] as string;
        }
    }
}
