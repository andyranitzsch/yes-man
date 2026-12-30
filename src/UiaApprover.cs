using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace ClaudeGate
{
    /// <summary>
    /// Finds an Orca chat approval card through Windows UI Automation and invokes its allow button.
    /// Chat cards do not respond to Enter, but their buttons expose the UIA Invoke pattern.
    /// </summary>
    internal static class UiaApprover
    {
        /// <summary>Invokes the chat tab button whose accessible name contains the agent title.</summary>
        public static bool FocusChatTab(IntPtr hwnd, string title, out string detail)
        {
            detail = null;
            if (hwnd == IntPtr.Zero)
            {
                detail = "Orca window not found";
                return false;
            }
            if (string.IsNullOrEmpty(title)) return false;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return false;
                var buttonCondition = new PropertyCondition(
                    AutomationElement.ControlTypeProperty, ControlType.Button);
                AutomationElementCollection buttons = root.FindAll(TreeScope.Descendants, buttonCondition);
                foreach (AutomationElement button in buttons)
                {
                    string name = button.Current.Name ?? "";
                    if (!name.Contains("Close tab")) continue;
                    if (name.IndexOf(title, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    object pattern;
                    if (!button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) continue;
                    ((InvokePattern)pattern).Invoke();
                    detail = "focused chat tab";
                    return true;
                }
                detail = "chat tab not found in the active workspace";
                return false;
            }
            catch (Exception ex)
            {
                detail = "UIA tab focus error: " + ex.Message;
                return false;
            }
        }

        public static bool TryApprove(IntPtr hwnd, out string detail)
        {
            detail = null;
            if (hwnd == IntPtr.Zero)
            {
                detail = "Orca window not found";
                return false;
            }
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null)
                {
                    detail = "Orca UI Automation root not found";
                    return false;
                }
                var buttonCondition = new PropertyCondition(
                    AutomationElement.ControlTypeProperty, ControlType.Button);
                AutomationElementCollection buttons = root.FindAll(TreeScope.Descendants, buttonCondition);

                var candidates = new List<AutomationElement>();
                foreach (AutomationElement button in buttons)
                {
                    string name = button.Current.Name ?? "";
                    if (!IsApprovalButtonName(name)) continue;
                    AutomationElement parent = TreeWalker.ControlViewWalker.GetParent(button);
                    for (int depth = 0; depth < 3 && parent != null; depth++)
                    {
                        if (LooksLikeApprovalCard(parent))
                        {
                            candidates.Add(button);
                            break;
                        }
                        parent = TreeWalker.ControlViewWalker.GetParent(parent);
                    }
                }
                if (candidates.Count == 0)
                {
                    detail = "no Orca approval card button found";
                    return false;
                }
                candidates.Sort(delegate(AutomationElement a, AutomationElement b)
                {
                    return Rank(a.Current.Name ?? "").CompareTo(Rank(b.Current.Name ?? ""));
                });

                Exception lastError = null;
                foreach (AutomationElement candidate in candidates)
                {
                    try
                    {
                        if (!candidate.Current.IsEnabled) continue;
                        object pattern;
                        if (!candidate.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) continue;
                        string name = candidate.Current.Name ?? "";
                        ((InvokePattern)pattern).Invoke();
                        detail = "clicked \"" + name + "\" on Orca approval card";
                        return true;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                    }
                }
                detail = lastError != null
                    ? "could not invoke approval button: " + lastError.Message
                    : "approval button not invokable";
                return false;
            }
            catch (Exception ex)
            {
                detail = "UIA error: " + ex.Message;
                return false;
            }
        }

        private static bool IsApprovalButtonName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return Regex.IsMatch(name, @"^(Allow|Approve|Accept)(\b|$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static int Rank(string name)
        {
            if (name.Equals("Allow", StringComparison.OrdinalIgnoreCase)) return 0;
            if (name.StartsWith("Allow for", StringComparison.OrdinalIgnoreCase)) return 1;
            if (name.StartsWith("Allow", StringComparison.OrdinalIgnoreCase)) return 2;
            if (name.StartsWith("Approve", StringComparison.OrdinalIgnoreCase)) return 3;
            return 4;
        }

        private static bool LooksLikeApprovalCard(AutomationElement parent)
        {
            string parentName = parent.Current.Name ?? "";
            if (!Regex.IsMatch(parentName, @"^(Allow|Approve|Accept|Plan|Review)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return false;
            }
            var childCondition = new PropertyCondition(
                AutomationElement.ControlTypeProperty, ControlType.Button);
            AutomationElementCollection children = parent.FindAll(TreeScope.Children, childCondition);
            bool hasDeny = false;
            foreach (AutomationElement child in children)
            {
                string name = child.Current.Name ?? "";
                if (name.StartsWith("Deny", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Reject", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Cancel", StringComparison.OrdinalIgnoreCase))
                {
                    hasDeny = true;
                }
            }
            return hasDeny;
        }
    }
}

