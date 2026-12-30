using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ClaudeGate
{
    internal sealed class AgentWait
    {
        public string Key;
        public string State;
        public string Kind;
        public string Agent;
        public string Title;
        public string Workspace;
        public string SessionId;
        public string PaneKey;
        public string WorktreeId;
        public string TerminalHandle;

        public string DisplayName
        {
            get
            {
                string name = Title;
                if (string.IsNullOrEmpty(name)) name = Workspace;
                if (string.IsNullOrEmpty(name)) name = Agent;
                if (string.IsNullOrEmpty(name)) name = Key;
                return name;
            }
        }
    }

    internal static class OrcaCli
    {
        public static string FindCli()
        {
            string overridden = Environment.GetEnvironmentVariable("CLAUDE_GATE_CLI");
            if (!string.IsNullOrEmpty(overridden) && File.Exists(overridden)) return overridden;

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string rawDir in pathEnv.Split(';'))
            {
                string dir = rawDir.Trim().Trim('"');
                if (dir.Length == 0) continue;
                foreach (string name in new string[] { "orca.exe", "orca.cmd", "orca.bat" })
                {
                    try
                    {
                        string candidate = Path.Combine(dir, name);
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch
                    {
                    }
                }
            }

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] known = new string[]
            {
                Path.Combine(local, "Programs", "orca", "resources", "bin", "orca.exe"),
                Path.Combine(local, "Programs", "Orca", "resources", "bin", "orca.exe")
            };
            foreach (string candidate in known)
            {
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        public static List<AgentWait> ListWaiting(out string error)
        {
            error = null;
            string cli = FindCli();
            if (cli == null)
            {
                error = "orca CLI not found. Install Orca or set CLAUDE_GATE_CLI to orca.exe.";
                return null;
            }
            string stdout;
            string stderr;
            if (!Run(cli, "agent list --json", out stdout, out stderr, out error)) return null;
            return ParseAgents(stdout, out error);
        }

        public static string ResolveTerminalHandle(string cli, string paneKey, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(paneKey)) return null;
            string stdout;
            string stderr;
            if (!Run(cli, "terminal list --json", out stdout, out stderr, out error)) return null;
            try
            {
                var root = JsonUtil.Parse(stdout) as Dictionary<string, object>;
                var resultObj = root != null && root.ContainsKey("result") ? root["result"] as Dictionary<string, object> : null;
                var terminals = resultObj != null && resultObj.ContainsKey("terminals") ? resultObj["terminals"] as object[] : null;
                if (terminals == null) return null;
                foreach (object item in terminals)
                {
                    var terminal = item as Dictionary<string, object>;
                    if (terminal == null) continue;
                    string handle = GetString(terminal, "handle");
                    if (string.IsNullOrEmpty(handle)) continue;
                    string tabId = GetString(terminal, "tabId");
                    string leafId = GetString(terminal, "leafId");
                    string candidateKey = !string.IsNullOrEmpty(tabId) && !string.IsNullOrEmpty(leafId) ? tabId + ":" + leafId : null;
                    if (candidateKey == paneKey || handle == paneKey) return handle;
                }
            }
            catch (Exception ex)
            {
                error = "could not parse orca terminal list JSON: " + ex.Message;
            }
            return null;
        }

        public static bool ActivateWorktree(string cli, string worktreeId, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(cli) || string.IsNullOrEmpty(worktreeId)) return false;
            string args = "worktree activate --worktree \"" + worktreeId.Replace("\"", "\\\"") + "\" --json";
            string stdout;
            string stderr;
            return Run(cli, args, out stdout, out stderr, out error);
        }

        public static bool SendEnterToTerminal(string cli, string handle, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(handle))
            {
                error = "terminal handle missing";
                return false;
            }
            string stdout;
            string stderr;
            if (!Run(cli, "terminal send --terminal " + handle + " --enter --json", out stdout, out stderr, out error)) return false;
            try
            {
                var root = JsonUtil.Parse(stdout) as Dictionary<string, object>;
                if (root != null && root.ContainsKey("ok") && root["ok"] is bool && !(bool)root["ok"])
                {
                    error = "orca terminal send returned ok=false";
                    return false;
                }
            }
            catch
            {
                // CLI exit code 0 is enough when output is not machine-readable.
            }
            return true;
        }

        private static bool Run(string cli, string arguments, out string stdout, out string stderr, out string error)
        {
            stdout = null;
            stderr = null;
            error = null;
            ProcessStartInfo psi = new ProcessStartInfo();
            string ext = "";
            try { ext = Path.GetExtension(cli).ToLowerInvariant(); } catch { }
            if (ext == ".cmd" || ext == ".bat")
            {
                psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                psi.Arguments = "/d /s /c \"\"" + cli + "\" " + arguments + "\"";
            }
            else
            {
                psi.FileName = cli;
                psi.Arguments = arguments;
            }
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = new UTF8Encoding(false);
            psi.StandardErrorEncoding = new UTF8Encoding(false);

            try
            {
                using (Process process = new Process())
                {
                    process.StartInfo = psi;
                    process.Start();
                    // The tray process detached its console, so inherited stdin can be an invalid
                    // handle that makes the Orca CLI launcher fail. Give children an immediate EOF.
                    process.StandardInput.Close();
                    var outTask = process.StandardOutput.ReadToEndAsync();
                    var errTask = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(6000))
                    {
                        try { process.Kill(); } catch { }
                        error = "orca CLI timed out: " + arguments;
                        return false;
                    }
                    stdout = outTask.Result;
                    stderr = errTask.Result;
                    if (process.ExitCode != 0)
                    {
                        string detail = Truncate((stderr ?? "").Trim(), 240);
                        if (string.IsNullOrEmpty(detail)) detail = Truncate((stdout ?? "").Trim(), 240);
                        error = "orca " + arguments + " failed (exit " + process.ExitCode + "): " + detail;
                        return false;
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = "orca CLI error: " + ex.Message;
                return false;
            }
        }

        public static List<AgentWait> ParseAgents(string json, out string error)
        {
            error = null;
            var result = new List<AgentWait>();
            try
            {
                var root = JsonUtil.Parse(json) as Dictionary<string, object>;
                if (root == null) { error = "orca CLI returned non-object JSON"; return null; }
                if (root.ContainsKey("ok") && root["ok"] is bool && !(bool)root["ok"])
                {
                    error = "orca CLI returned ok=false";
                    return null;
                }
                var resultObj = root.ContainsKey("result") ? root["result"] as Dictionary<string, object> : null;
                var agents = resultObj != null && resultObj.ContainsKey("agents") ? resultObj["agents"] as object[] : null;
                if (agents == null) return result;

                int index = 0;
                foreach (object item in agents)
                {
                    index++;
                    var agent = item as Dictionary<string, object>;
                    if (agent == null) continue;
                    string state = GetString(agent, "state");
                    if (!string.Equals(state, "blocked", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(state, "waiting", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string key = FirstNonEmpty(
                        GetString(agent, "orcaSessionId"),
                        GetString(agent, "paneKey"),
                        GetString(agent, "terminalId"),
                        GetString(agent, "terminalHandle"),
                        GetString(agent, "handle"),
                        GetString(agent, "id"));
                    string title = GetString(agent, "title");
                    string workspace = GetString(agent, "workspace");
                    if (string.IsNullOrEmpty(key)) key = "agent:" + (title ?? "") + ":" + (workspace ?? "") + ":" + index;
                    var wait = new AgentWait();
                    wait.Key = key;
                    wait.State = state;
                    wait.Kind = GetString(agent, "kind");
                    wait.Agent = GetString(agent, "agent");
                    wait.Title = title;
                    wait.Workspace = workspace;
                    wait.SessionId = GetString(agent, "orcaSessionId");
                    wait.PaneKey = GetString(agent, "paneKey");
                    wait.WorktreeId = GetString(agent, "worktreeId");
                    wait.TerminalHandle = FirstNonEmpty(
                        GetString(agent, "terminalId"),
                        GetString(agent, "terminalHandle"),
                        GetString(agent, "handle"));
                    result.Add(wait);
                }
            }
            catch (Exception ex)
            {
                error = "could not parse orca agent list JSON: " + ex.Message;
                return null;
            }
            return result;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            object value = dict[key];
            if (value == null) return null;
            return value as string;
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (string value in values)
            {
                if (!string.IsNullOrEmpty(value)) return value;
            }
            return null;
        }

        private static string Truncate(string value, int max)
        {
            if (value == null) return "";
            return value.Length <= max ? value : value.Substring(0, max) + "...";
        }
    }
}

