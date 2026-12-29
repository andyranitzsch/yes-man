using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ClaudeGate
{
    /// <summary>
    /// Claude Code PermissionRequest hook entry point. Reads the hook JSON on stdin.
    /// Writes an allow decision on stdout only when policy, lease, and a rule all agree.
    /// Any error produces no output and exit code 0, which leaves Claude's normal prompt.
    /// </summary>
    internal static class HookMode
    {
        private static readonly TimeSpan LeaseMaxAge = TimeSpan.FromSeconds(20);

        public static int Run()
        {
            try
            {
                Console.InputEncoding = new UTF8Encoding(false);
                string raw;
                using (var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                {
                    raw = reader.ReadToEnd();
                }
                if (string.IsNullOrWhiteSpace(raw)) return 0;

                var input = JsonUtil.Parse(raw) as Dictionary<string, object>;
                if (input == null) return 0;

                string eventName = Engine.GetString(input, "hook_event_name");
                if (!string.IsNullOrEmpty(eventName) &&
                    !eventName.Equals("PermissionRequest", StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }

                string home = Paths.HomeDir;
                string policyPath = Path.Combine(home, "policy.json");
                if (!File.Exists(policyPath)) return 0;

                Policy policy;
                try
                {
                    policy = PolicyStore.Load(policyPath);
                }
                catch (Exception ex)
                {
                    WriteAudit(home, "error", input, null, "policy-load-failed: " + ex.Message);
                    return 0;
                }

                if (!policy.enabled) return 0;

                if (policy.paused)
                {
                    WriteAudit(home, "paused", input, null, "paused");
                    return 0;
                }

                if (!LeaseIsFresh(home))
                {
                    WriteAudit(home, "lease-expired", input, null, "tray app heartbeat missing or stale");
                    return 0;
                }

                Evaluation evaluation = Engine.Match(policy, input);
                if (!evaluation.Matched)
                {
                    WriteAudit(home, "ask", input, evaluation, evaluation.Reason);
                    return 0;
                }

                if (policy.dryRun)
                {
                    WriteAudit(home, "would-allow", input, evaluation, "dry-run");
                    return 0;
                }

                WriteAudit(home, "allow", input, evaluation, evaluation.Reason);
                WriteAllowDecision();
                return 0;
            }
            catch (Exception ex)
            {
                try
                {
                    WriteAudit(Paths.HomeDir, "error", null, null, ex.GetType().Name + ": " + ex.Message);
                }
                catch
                {
                }
                return 0;
            }
        }

        private static bool LeaseIsFresh(string home)
        {
            try
            {
                string heartbeat = Path.Combine(home, "heartbeat");
                if (!File.Exists(heartbeat)) return false;
                DateTime written = File.GetLastWriteTimeUtc(heartbeat);
                double age = (DateTime.UtcNow - written).TotalSeconds;
                return age >= -5 && age <= LeaseMaxAge.TotalSeconds;
            }
            catch
            {
                return false;
            }
        }

        private static void WriteAllowDecision()
        {
            var decision = new Dictionary<string, object>();
            var specific = new Dictionary<string, object>();
            var decisionBody = new Dictionary<string, object>();
            decisionBody["behavior"] = "allow";
            specific["hookEventName"] = "PermissionRequest";
            specific["decision"] = decisionBody;
            decision["hookSpecificOutput"] = specific;
            Console.Out.Write(JsonUtil.ToCompact(decision));
            Console.Out.Flush();
        }

        private static void WriteAudit(
            string home,
            string decision,
            Dictionary<string, object> input,
            Evaluation evaluation,
            string reason)
        {
            var entry = new Dictionary<string, object>();
            entry["decision"] = decision;
            entry["tool"] = input != null ? Engine.GetString(input, "tool_name") : null;
            entry["rule"] = evaluation != null ? evaluation.Rule : null;
            entry["reason"] = reason;
            entry["subject"] = Truncate(evaluation != null ? evaluation.Subject : null, 500);
            entry["cwd"] = input != null ? Engine.GetString(input, "cwd") : null;
            entry["session"] = input != null ? Engine.GetString(input, "session_id") : null;
            AuditLog.Append(home, entry);
        }

        private static string Truncate(string value, int max)
        {
            if (value == null) return null;
            return value.Length <= max ? value : value.Substring(0, max) + "...";
        }
    }
}
