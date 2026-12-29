using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ClaudeGate
{
    internal sealed class MainForm : Form
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private Policy policy;
        private bool loading;
        private bool exiting;

        private CheckBox chkEnabled;
        private CheckBox chkDryRun;
        private CheckBox chkPauded;
        private CheckBox chkAutoStart;
        private Label lblHook;
        private Label lblHint;
        private Button btnInstallHook;
        private Button btnRemoveHook;
        private Button btnOpenPolicy;
        private Button btnOpenLog;

        private TabControl tabs;
        private DataGridView gridRules;
        private DataGridView gridActivity;
        private Button btnAddRule;
        private Button btnDeleteRule;
        private Button btnSaveRules;
        private Button btnRefreshActivity;
        private ToolStripStatusLabel statusLabel;

        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private ToolStripMenuItem trayPauseItem;
        private Timer heartbeatTimer;
        private Icon appIcon;

        public MainForm()
        {
            Text = "ClaudeGate 0.2.0 - Claude Code auto-approval";
            Width = 1040;
            Height = 700;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(820, 520);
            appIcon = LoadAppIcon();
            if (appIcon != null) Icon = appIcon;

            BuildUi();
            BuildTray();

            heartbeatTimer = new Timer();
            heartbeatTimer.Interval = 3000;
            heartbeatTimer.Tick += OnHeartbeatTick;

            LoadPolicyIntoUi();
            heartbeatTimer.Start();
            WriteHeartbeat();
            UpdateHookLabel();
            UpdateStatus();
        }

        private void BuildUi()
        {
            var top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 136;
            top.Padding = new Padding(12);

            chkEnabled = new CheckBox();
            chkEnabled.Text = "Enable auto-approve";
            chkEnabled.AutoSize = true;
            chkEnabled.Location = new Point(12, 12);
            chkEnabled.CheckedChanged += OnToggleChanged;
            top.Controls.Add(chkEnabled);

            chkDryRun = new CheckBox();
            chkDryRun.Text = "Dry-run (log only, never allow)";
            chkDryRun.AutoSize = true;
            chkDryRun.Location = new Point(230, 12);
            chkDryRun.CheckedChanged += OnToggleChanged;
            top.Controls.Add(chkDryRun);

            chkPauded = new CheckBox();
            chkPauded.Text = "Paused";
            chkPauded.AutoSize = true;
            chkPauded.Location = new Point(480, 12);
            chkPauded.CheckedChanged += OnToggleChanged;
            top.Controls.Add(chkPauded);

            lblHook = new Label();
            lblHook.AutoSize = false;
            lblHook.Location = new Point(12, 44);
            lblHook.Size = new Size(610, 22);
            lblHook.Text = "Claude hook: checking...";
            top.Controls.Add(lblHook);

            btnInstallHook = new Button();
            btnInstallHook.Text = "Install hook";
            btnInstallHook.Location = new Point(630, 40);
            btnInstallHook.Size = new Size(110, 28);
            btnInstallHook.Click += OnInstallHook;
            top.Controls.Add(btnInstallHook);

            btnRemoveHook = new Button();
            btnRemoveHook.Text = "Remove hook";
            btnRemoveHook.Location = new Point(748, 40);
            btnRemoveHook.Size = new Size(110, 28);
            btnRemoveHook.Click += OnRemoveHook;
            top.Controls.Add(btnRemoveHook);

            chkAutoStart = new CheckBox();
            chkAutoStart.Text = "Start with Windows";
            chkAutoStart.AutoSize = true;
            chkAutoStart.Location = new Point(630, 78);
            chkAutoStart.CheckedChanged += OnAutoStartChanged;
            top.Controls.Add(chkAutoStart);

            btnOpenPolicy = new Button();
            btnOpenPolicy.Text = "Open policy.json";
            btnOpenPolicy.Location = new Point(12, 76);
            btnOpenPolicy.Size = new Size(130, 26);
            btnOpenPolicy.Click += OnOpenPolicy;
            top.Controls.Add(btnOpenPolicy);

            btnOpenLog = new Button();
            btnOpenLog.Text = "Open audit log";
            btnOpenLog.Location = new Point(150, 76);
            btnOpenLog.Size = new Size(130, 26);
            btnOpenLog.Click += OnOpenLog;
            top.Controls.Add(btnOpenLog);

            lblHint = new Label();
            lblHint.AutoSize = false;
            lblHint.Location = new Point(12, 110);
            lblHint.Size = new Size(1000, 20);
            lblHint.ForeColor = SystemColors.GrayText;
            lblHint.Text = "Fail-safe: allow only when this tray app is running, hook is installed, master switch is on, not paused, and dry-run is off. Anything unknown goes to Claude's normal prompt.";
            top.Controls.Add(lblHint);

            tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;

            var rulesPage = new TabPage("Rules");
            var rulesButtons = new Panel();
            rulesButtons.Dock = DockStyle.Top;
            rulesButtons.Height = 42;

            btnAddRule = new Button();
            btnAddRule.Text = "Add rule";
            btnAddRule.Location = new Point(8, 8);
            btnAddRule.Size = new Size(90, 26);
            btnAddRule.Click += OnAddRule;
            rulesButtons.Controls.Add(btnAddRule);

            btnDeleteRule = new Button();
            btnDeleteRule.Text = "Delete selected";
            btnDeleteRule.Location = new Point(106, 8);
            btnDeleteRule.Size = new Size(110, 26);
            btnDeleteRule.Click += OnDeleteRule;
            rulesButtons.Controls.Add(btnDeleteRule);

            btnSaveRules = new Button();
            btnSaveRules.Text = "Save rules";
            btnSaveRules.Location = new Point(224, 8);
            btnSaveRules.Size = new Size(90, 26);
            btnSaveRules.Click += OnSaveRules;
            rulesButtons.Controls.Add(btnSaveRules);

            var rulesHint = new Label();
            rulesHint.AutoSize = true;
            rulesHint.Location = new Point(330, 13);
            rulesHint.ForeColor = SystemColors.GrayText;
            rulesHint.Text = "Tool(s): pipe-separated. Bash subject = command (simple commands only); file tools = workspace-relative path; others = input JSON.";
            rulesButtons.Controls.Add(rulesHint);

            gridRules = new DataGridView();
            gridRules.Dock = DockStyle.Fill;
            gridRules.AllowUserToAddRows = true;
            gridRules.AllowUserToDeleteRows = true;
            gridRules.RowHeadersVisible = false;
            gridRules.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
            gridRules.RowTemplate.Height = 24;
            gridRules.Columns.Add(new DataGridViewCheckBoxColumn());
            gridRules.Columns[0].HeaderText = "On";
            gridRules.Columns[0].Width = 44;
            gridRules.Columns.Add(new DataGridViewTextBoxColumn());
            gridRules.Columns[1].HeaderText = "Tool(s)";
            gridRules.Columns[1].Width = 170;
            gridRules.Columns.Add(new DataGridViewTextBoxColumn());
            gridRules.Columns[2].HeaderText = "Match regex";
            gridRules.Columns[2].Width = 420;
            gridRules.Columns.Add(new DataGridViewTextBoxColumn());
            gridRules.Columns[3].HeaderText = "Note";
            gridRules.Columns[3].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

            rulesPage.Controls.Add(gridRules);
            rulesPage.Controls.Add(rulesButtons);

            var activityPage = new TabPage("Activity");
            var activityButtons = new Panel();
            activityButtons.Dock = DockStyle.Top;
            activityButtons.Height = 42;

            btnRefreshActivity = new Button();
            btnRefreshActivity.Text = "Refresh";
            btnRefreshActivity.Location = new Point(8, 8);
            btnRefreshActivity.Size = new Size(90, 26);
            btnRefreshActivity.Click += delegate { RefreshActivity(); };
            activityButtons.Controls.Add(btnRefreshActivity);

            var activityHint = new Label();
            activityHint.AutoSize = true;
            activityHint.Location = new Point(110, 13);
            activityHint.ForeColor = SystemColors.GrayText;
            activityHint.Text = "Newest first. Decisions: allow, would-allow (dry-run), ask (not matched/denied), paused, lease-expired, error.";
            activityButtons.Controls.Add(activityHint);

            gridActivity = new DataGridView();
            gridActivity.Dock = DockStyle.Fill;
            gridActivity.ReadOnly = true;
            gridActivity.AllowUserToAddRows = false;
            gridActivity.AllowUserToDeleteRows = false;
            gridActivity.RowHeadersVisible = false;
            gridActivity.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            gridActivity.RowTemplate.Height = 22;
            gridActivity.Columns.Add("time", "Time");
            gridActivity.Columns[0].Width = 140;
            gridActivity.Columns.Add("decision", "Decision");
            gridActivity.Columns[1].Width = 90;
            gridActivity.Columns.Add("tool", "Tool");
            gridActivity.Columns[2].Width = 130;
            gridActivity.Columns.Add("rule", "Rule");
            gridActivity.Columns[3].Width = 120;
            gridActivity.Columns.Add("reason", "Reason");
            gridActivity.Columns[4].Width = 120;
            gridActivity.Columns.Add("subject", "Subject");
            gridActivity.Columns[5].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

            activityPage.Controls.Add(gridActivity);
            activityPage.Controls.Add(activityButtons);

            tabs.TabPages.Add(rulesPage);
            tabs.TabPages.Add(activityPage);

            var status = new StatusStrip();
            statusLabel = new ToolStripStatusLabel();
            statusLabel.Spring = true;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            status.Items.Add(statusLabel);

            Controls.Add(tabs);
            Controls.Add(top);
            Controls.Add(status);

            FormClosing += OnFormClosing;
            FormClosed += OnFormClosed;
        }

        private void BuildTray()
        {
            trayMenu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem("Open ClaudeGate");
            openItem.Click += delegate { ShowFromTray(); };
            trayMenu.Items.Add(openItem);
            trayPauseItem = new ToolStripMenuItem("Pause auto-approve");
            trayPauseItem.Click += delegate
            {
                if (policy == null) return;
                chkPauded.Checked = !chkPauded.Checked;
            };
            trayMenu.Items.Add(trayPauseItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate
            {
                exiting = true;
                Close();
            };
            trayMenu.Items.Add(exitItem);

            trayIcon = new NotifyIcon();
            trayIcon.Icon = appIcon != null ? appIcon : SystemIcons.Shield;
            trayIcon.Text = "ClaudeGate";
            trayIcon.ContextMenuStrip = trayMenu;
            trayIcon.Visible = true;
            trayIcon.DoubleClick += delegate { ShowFromTray(); };
        }

        private void ShowFromTray()
        {
            ShowInTaskbar = true;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!exiting)
            {
                e.Cancel = true;
                Hide();
                ShowInTaskbar = false;
            }
        }

        private void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            try { heartbeatTimer.Stop(); } catch { }
            try { if (File.Exists(Paths.HeartbeatPath)) File.Delete(Paths.HeartbeatPath); } catch { }
            try { trayIcon.Visible = false; trayIcon.Dispose(); } catch { }
            try { if (appIcon != null) appIcon.Dispose(); } catch { }
        }

        private static Icon LoadAppIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return null; }
        }

        private void LoadPolicyIntoUi()
        {
            try
            {
                policy = PolicyStore.LoadOrCreate();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "Could not load policy.json:\n\n" + ex.Message + "\n\nStarting with safe defaults. Saving changes will replace the invalid file.",
                    "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                policy = Policy.CreateDefault();
            }

            loading = true;
            try
            {
                chkEnabled.Checked = policy.enabled;
                chkDryRun.Checked = policy.dryRun;
                chkPauded.Checked = policy.paused;
                try { chkAutoStart.Checked = IsAutoStartEnabled(); }
                catch { chkAutoStart.Checked = false; }

                gridRules.Rows.Clear();
                foreach (var rule in policy.rules)
                {
                    gridRules.Rows.Add(rule.enabled, rule.tool, rule.pattern, rule.note);
                }
            }
            finally
            {
                loading = false;
            }
            RefreshActivity();
        }

        private void OnToggleChanged(object sender, EventArgs e)
        {
            if (loading || policy == null) return;
            policy.enabled = chkEnabled.Checked;
            policy.dryRun = chkDryRun.Checked;
            policy.paused = chkPauded.Checked;
            try
            {
                PolicyStore.Save(policy);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save policy: " + ex.Message, "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            UpdateStatus();
        }

        private void OnAutoStartChanged(object sender, EventArgs e)
        {
            if (loading) return;
            try
            {
                SetAutoStart(chkAutoStart.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not change startup setting: " + ex.Message, "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
                loading = true;
                try { chkAutoStart.Checked = IsAutoStartEnabled(); } catch { }
                loading = false;
            }
        }

        private static bool IsAutoStartEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
            {
                if (key == null) return false;
                return key.GetValue("ClaudeGate") is string && !string.IsNullOrEmpty((string)key.GetValue("ClaudeGate"));
            }
        }

        private static void SetAutoStart(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key == null) throw new InvalidOperationException("Could not open the HKCU Run key.");
                if (enabled) key.SetValue("ClaudeGate", "\"" + Application.ExecutablePath + "\"");
                else key.DeleteValue("ClaudeGate", false);
            }
        }

        private void OnAddRule(object sender, EventArgs e)
        {
            gridRules.Rows.Add(true, "Bash", "", "new rule");
            tabs.SelectedIndex = 0;
            int index = gridRules.Rows.Count - 2; // last real row; the final row is the add-new placeholder
            if (index >= 0) gridRules.CurrentCell = gridRules.Rows[index].Cells[1];
        }

        private void OnDeleteRule(object sender, EventArgs e)
        {
            if (gridRules.SelectedRows.Count == 0) return;
            foreach (DataGridViewRow row in gridRules.SelectedRows)
            {
                if (!row.IsNewRow) gridRules.Rows.Remove(row);
            }
        }

        private void OnSaveRules(object sender, EventArgs e)
        {
            string error;
            List<Rule> rules = ReadRulesFromGrid(out error);
            if (rules == null)
            {
                MessageBox.Show(this, error, "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            policy.rules = rules;
            policy.enabled = chkEnabled.Checked;
            policy.dryRun = chkDryRun.Checked;
            policy.paused = chkPauded.Checked;
            try
            {
                PolicyStore.Save(policy);
                statusLabel.Text = "Rules saved at " + DateTime.Now.ToString("HH:mm:ss") + ". " + StatusText();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save policy: " + ex.Message, "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private List<Rule> ReadRulesFromGrid(out string error)
        {
            error = null;
            var rules = new List<Rule>();
            gridRules.EndEdit();
            int n = 0;
            foreach (DataGridViewRow row in gridRules.Rows)
            {
                if (row.IsNewRow) continue;
                bool enabled = Convert.ToBoolean(row.Cells[0].Value ?? false);
                string tool = Convert.ToString(row.Cells[1].Value ?? "").Trim();
                string pattern = Convert.ToString(row.Cells[2].Value ?? "").Trim();
                string note = Convert.ToString(row.Cells[3].Value ?? "").Trim();
                if (tool.Length == 0 && pattern.Length == 0) continue;
                if (tool.Length == 0 || pattern.Length == 0)
                {
                    error = "Each rule needs both a tool and a regex (row " + (row.Index + 1) + ").";
                    return null;
                }
                try
                {
                    new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
                }
                catch (ArgumentException ex)
                {
                    error = "Invalid regex in row " + (row.Index + 1) + ": " + ex.Message;
                    return null;
                }
                n++;
                rules.Add(new Rule(enabled, "rule-" + n, tool, pattern, note));
            }
            return rules;
        }

        private void OnInstallHook(object sender, EventArgs e)
        {
            if (HookInstaller.IsInstalled())
            {
                MessageBox.Show(this, "The ClaudeGate hook is already installed.", "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string settings = Paths.ClaudeSettingsPath;
            string message = "Install ClaudeGate into Claude Code's PermissionRequest hooks?\n\n" +
                "Settings file:\n" + settings + "\n\n" +
                "The hook runs ClaudeGate.exe hook for permission prompts. It allows a request only when:\n" +
                "- this tray app is running (fresh heartbeat),\n" +
                "- auto-approve is enabled and not paused,\n" +
                "- dry-run is off, and\n" +
                "- an enabled rule matches. Everything else falls back to Claude's normal prompt.\n\n" +
                "A backup is written as settings.json.claudegate.bak.";
            if (MessageBox.Show(this, message, "Install hook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                HookInstaller.Install(Application.ExecutablePath);
                UpdateHookLabel();
                UpdateStatus();
                MessageBox.Show(this, "Hook installed. Dry-run is on by default; review Activity, then enable auto-approve.", "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not install hook: " + ex.Message, "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnRemoveHook(object sender, EventArgs e)
        {
            if (!HookInstaller.IsInstalled())
            {
                MessageBox.Show(this, "The ClaudeGate hook is not installed.", "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "Remove ClaudeGate from Claude Code's PermissionRequest hooks?", "Remove hook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                HookInstaller.Uninstall();
                UpdateHookLabel();
                UpdateStatus();
                MessageBox.Show(this, "Hook removed.", "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not remove hook: " + ex.Message, "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnOpenPolicy(object sender, EventArgs e)
        {
            try
            {
                if (!File.Exists(Paths.PolicyPath)) PolicyStore.Save(policy);
                Process.Start(Paths.PolicyPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open policy file: " + ex.Message, "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnOpenLog(object sender, EventArgs e)
        {
            try
            {
                Paths.EnsureHome();
                if (!File.Exists(Paths.AuditPath)) File.WriteAllText(Paths.AuditPath, "");
                Process.Start(Paths.AuditPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open audit log: " + ex.Message, "ClaudeGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RefreshActivity()
        {
            List<string> lines;
            try
            {
                lines = AuditLog.ReadTailLines(Paths.AuditPath, 300);
            }
            catch
            {
                return;
            }
            gridActivity.Rows.Clear();
            foreach (string line in lines)
            {
                try
                {
                    var d = JsonUtil.Parse(line) as Dictionary<string, object>;
                    if (d == null) continue;
                    string ts = GetString(d, "ts");
                    string display = ts;
                    DateTime parsed;
                    if (DateTime.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed))
                    {
                        display = parsed.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                    }
                    gridActivity.Rows.Add(
                        display,
                        GetString(d, "decision"),
                        GetString(d, "tool"),
                        GetString(d, "rule"),
                        GetString(d, "reason"),
                        GetString(d, "subject"));
                }
                catch
                {
                }
            }
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return "";
            object value = dict[key];
            return value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private void OnHeartbeatTick(object sender, EventArgs e)
        {
            WriteHeartbeat();
            if (Visible && tabs.SelectedIndex == 1) RefreshActivity();
        }

        private static void WriteHeartbeat()
        {
            try
            {
                Paths.EnsureHome();
                File.WriteAllText(Paths.HeartbeatPath, DateTime.UtcNow.ToString("o"));
            }
            catch
            {
            }
        }

        private void UpdateHookLabel()
        {
            bool installed = HookInstaller.IsInstalled();
            lblHook.Text = installed
                ? "Claude hook: INSTALLED (" + Paths.ClaudeSettingsPath + ")"
                : "Claude hook: NOT installed";
        }

        private void UpdateStatus()
        {
            statusLabel.Text = StatusText();
            if (trayPauseItem != null && policy != null)
            {
                trayPauseItem.Text = policy.paused ? "Resume auto-approve" : "Pause auto-approve";
            }
        }

        private string StatusText()
        {
            if (policy == null) return "";
            string state;
            if (!policy.enabled) state = "OFF";
            else if (policy.paused) state = "PAUSED";
            else if (policy.dryRun) state = "DRY-RUN (logs only)";
            else state = "ACTIVE - auto-approving matched requests";
            return "Auto-approve: " + state + " | Tray heartbeat: alive | Hook: " + (HookInstaller.IsInstalled() ? "installed" : "not installed");
        }
    }
}
