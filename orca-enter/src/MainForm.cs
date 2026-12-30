using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OrcaEnter
{
    internal sealed class MainForm : Form
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const int PollMs = 700;
        private const int RetryMs = 2500;
        private const int MaxPresses = 5;

        private readonly AppSettings settings;
        private readonly bool dryRun;
        private readonly PromptTracker tracker = new PromptTracker();
        private readonly object trackerLock = new object();
        private readonly object logLock = new object();
        private readonly Dictionary<string, string> terminalHandles = new Dictionary<string, string>(StringComparer.Ordinal);

        private volatile bool workerEnabled;
        private volatile bool running = true;
        private Thread worker;
        private int pressCount;
        private int pendingCount;
        private string lastCliError;
        private DateTime lastCliErrorAt = DateTime.MinValue;

        private bool loading;
        private bool exiting;
        private CheckBox chkEnabled;
        private CheckBox chkAutoStart;
        private Label lblStatus;
        private Label lblWarning;
        private Button btnOpenLog;
        private DataGridView gridLog;
        private ToolStripStatusLabel statusLabel;
        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private ToolStripMenuItem trayEnabledItem;
        private OverlayForm overlay;
        private Icon appIcon;

        public MainForm()
        {
            dryRun = Paths.DryRun;
            settings = SettingsStore.Load();
            workerEnabled = settings.enabled;

            Text = "OrcaEnter 0.1.0 - auto-press Enter in Orca prompts" + (dryRun ? " [DRY-RUN]" : "");
            Width = 1080;
            Height = 680;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(820, 480);
            appIcon = LoadAppIcon();
            if (appIcon != null) Icon = appIcon;

            BuildUi();
            BuildTray();
            overlay = new OverlayForm(delegate { chkEnabled.Checked = !chkEnabled.Checked; });
            overlay.Show();

            loading = true;
            try
            {
                chkEnabled.Checked = settings.enabled;
                try { chkAutoStart.Checked = IsAutoStartEnabled(); } catch { chkAutoStart.Checked = false; }
            }
            finally
            {
                loading = false;
            }

            worker = new Thread(WorkerLoop);
            worker.IsBackground = true;
            worker.Name = "OrcaEnterWatcher";
            worker.Start();
            UpdateTrayText();
            UpdateStatusUi();
        }

        private void BuildUi()
        {
            var top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 128;

            chkEnabled = new CheckBox();
            chkEnabled.Text = "Auto-press Enter when an Orca agent is blocked or waiting on a prompt";
            chkEnabled.AutoSize = true;
            chkEnabled.Location = new Point(12, 12);
            chkEnabled.CheckedChanged += OnEnabledChanged;
            top.Controls.Add(chkEnabled);

            chkAutoStart = new CheckBox();
            chkAutoStart.Text = "Start with Windows";
            chkAutoStart.AutoSize = true;
            chkAutoStart.Location = new Point(12, 42);
            chkAutoStart.CheckedChanged += OnAutoStartChanged;
            top.Controls.Add(chkAutoStart);

            btnOpenLog = new Button();
            btnOpenLog.Text = "Open activity log";
            btnOpenLog.Location = new Point(180, 38);
            btnOpenLog.Size = new Size(130, 26);
            btnOpenLog.Click += delegate { OpenLog(); };
            top.Controls.Add(btnOpenLog);

            lblStatus = new Label();
            lblStatus.AutoSize = false;
            lblStatus.Location = new Point(330, 42);
            lblStatus.Size = new Size(720, 22);
            lblStatus.Text = "Starting watcher...";
            top.Controls.Add(lblStatus);

            lblWarning = new Label();
            lblWarning.AutoSize = false;
            lblWarning.Location = new Point(12, 74);
            lblWarning.Size = new Size(1040, 46);
            lblWarning.ForeColor = SystemColors.GrayText;
            lblWarning.Text = dryRun
                ? "DRY-RUN: detects waiting agents and logs would-press, but clicks nothing and sends no keys."
                : "Warning: auto-accepts any prompt Orca reports as blocked or waiting. Terminal agents get Enter in their terminal; " +
                  "chat agents get their tab focused and Allow/Approve clicked. This includes destructive actions and questions. " +
                  "Pause from here, the overlay, or the tray.";
            top.Controls.Add(lblWarning);

            gridLog = new DataGridView();
            gridLog.Dock = DockStyle.Fill;
            gridLog.ReadOnly = true;
            gridLog.AllowUserToAddRows = false;
            gridLog.AllowUserToDeleteRows = false;
            gridLog.RowHeadersVisible = false;
            gridLog.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            gridLog.RowTemplate.Height = 22;
            gridLog.Columns.Add("time", "Time");
            gridLog.Columns[0].Width = 150;
            gridLog.Columns.Add("action", "Action");
            gridLog.Columns[1].Width = 110;
            gridLog.Columns.Add("agent", "Agent / prompt");
            gridLog.Columns[2].Width = 260;
            gridLog.Columns.Add("workspace", "Workspace");
            gridLog.Columns[3].Width = 160;
            gridLog.Columns.Add("state", "State");
            gridLog.Columns[4].Width = 70;
            gridLog.Columns.Add("detail", "Detail");
            gridLog.Columns[5].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

            var status = new StatusStrip();
            statusLabel = new ToolStripStatusLabel();
            statusLabel.Spring = true;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            status.Items.Add(statusLabel);

            Controls.Add(gridLog);
            Controls.Add(top);
            Controls.Add(status);

            FormClosing += OnFormClosing;
            FormClosed += OnFormClosed;
        }

        private void BuildTray()
        {
            trayMenu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem("Open OrcaEnter");
            openItem.Click += delegate { ShowFromTray(); };
            trayMenu.Items.Add(openItem);
            trayEnabledItem = new ToolStripMenuItem();
            trayEnabledItem.Click += delegate
            {
                chkEnabled.Checked = !chkEnabled.Checked;
            };
            trayMenu.Items.Add(trayEnabledItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate
            {
                exiting = true;
                Close();
            };
            trayMenu.Items.Add(exitItem);

            trayIcon = new NotifyIcon();
            trayIcon.Icon = appIcon != null ? appIcon : SystemIcons.Application;
            trayIcon.Text = "OrcaEnter";
            trayIcon.ContextMenuStrip = trayMenu;
            trayIcon.Visible = true;
            trayIcon.DoubleClick += delegate { ShowFromTray(); };
            UpdateTrayText();
        }

        private static Icon LoadAppIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return null; }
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
            running = false;
            try { if (worker != null) worker.Join(1500); } catch { }
            try { if (overlay != null) overlay.Close(); } catch { }
            try { trayIcon.Visible = false; trayIcon.Dispose(); } catch { }
            try { if (appIcon != null) appIcon.Dispose(); } catch { }
        }

        private void OnEnabledChanged(object sender, EventArgs e)
        {
            if (loading) return;
            settings.enabled = chkEnabled.Checked;
            workerEnabled = chkEnabled.Checked;
            SettingsStore.Save(settings);
            LogEvent(workerEnabled ? "enabled" : "paused", null, workerEnabled ? "watcher active" : "watcher paused");
            UpdateTrayText();
            UpdateStatusUi();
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
                MessageBox.Show(this, "Could not change startup setting: " + ex.Message, "OrcaEnter", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
                string value = key.GetValue("OrcaEnter") as string;
                return !string.IsNullOrEmpty(value);
            }
        }

        private static void SetAutoStart(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key == null) throw new InvalidOperationException("Could not open the HKCU Run key.");
                if (enabled) key.SetValue("OrcaEnter", "\"" + Application.ExecutablePath + "\"");
                else key.DeleteValue("OrcaEnter", false);
            }
        }

        private void OpenLog()
        {
            try
            {
                Paths.EnsureHome();
                if (!File.Exists(Paths.LogPath)) File.WriteAllText(Paths.LogPath, "");
                Process.Start(Paths.LogPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open log: " + ex.Message, "OrcaEnter", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void WorkerLoop()
        {
            var cleared = new List<AgentWait>();
            var presses = new List<PressRequest>();
            while (running)
            {
                if (!workerEnabled)
                {
                    cleared.Clear();
                    lock (trackerLock)
                    {
                        tracker.Reset(cleared);
                    }
                    foreach (AgentWait agent in cleared) LogEvent("paused-clear", agent, "watcher paused");
                    pendingCount = 0;
                    UpdateStatusUi();
                    Thread.Sleep(300);
                    continue;
                }

                try
                {
                    string error;
                    List<AgentWait> waiting = OrcaCli.ListWaiting(out error);
                    if (waiting == null)
                    {
                        pendingCount = 0;
                        ReportCliError(error ?? "orca agent list failed");
                        UpdateStatusUi();
                        Thread.Sleep(1000);
                        continue;
                    }
                    ClearCliError();

                    cleared.Clear();
                    presses.Clear();
                    lock (trackerLock)
                    {
                        tracker.Tick(waiting, RetryMs, dryRun ? 1 : MaxPresses, presses, cleared);
                    }
                    pendingCount = waiting.Count;

                    foreach (AgentWait agent in cleared)
                    {
                        LogEvent("cleared", agent, "agent no longer blocked or waiting");
                    }

                    foreach (PressRequest request in presses)
                    {
                        if (dryRun)
                        {
                            string route = IsTerminalAgent(request.Agent) ? "terminal handle path" : "Orca approval card UIA path";
                            LogEvent("would-press", request.Agent, "dry-run; no action taken (" + route + ")");
                            continue;
                        }
                        string sendError = null;
                        bool sent = false;
                        string detail = null;
                        if (IsTerminalAgent(request.Agent))
                        {
                            string cli = OrcaCli.FindCli();
                            string handle;
                            if (cli != null && !string.IsNullOrEmpty(request.Agent.PaneKey))
                            {
                                if (!terminalHandles.TryGetValue(request.Agent.PaneKey, out handle))
                                {
                                    string resolveError;
                                    handle = OrcaCli.ResolveTerminalHandle(cli, request.Agent.PaneKey, out resolveError);
                                    if (!string.IsNullOrEmpty(handle)) terminalHandles[request.Agent.PaneKey] = handle;
                                }
                                if (!string.IsNullOrEmpty(handle))
                                {
                                    sent = OrcaCli.SendEnterToTerminal(cli, handle, out sendError);
                                    if (sent) detail = "Enter sent to terminal " + handle + " (attempt " + request.Attempt + ")";
                                }
                            }
                        }
                        if (!sent && sendError == null && !IsTerminalAgent(request.Agent))
                        {
                            string cli = OrcaCli.FindCli();
                            if (cli != null && !string.IsNullOrEmpty(request.Agent.WorktreeId))
                            {
                                string activateError;
                                OrcaCli.ActivateWorktree(cli, request.Agent.WorktreeId, out activateError);
                                Thread.Sleep(200);
                            }
                            IntPtr hwnd = EnterSender.FindOrcaWindow();
                            if (!string.IsNullOrEmpty(request.Agent.Title))
                            {
                                string focusDetail;
                                if (UiaApprover.FocusChatTab(hwnd, request.Agent.Title, out focusDetail))
                                {
                                    Thread.Sleep(400);
                                }
                            }
                            sent = UiaApprover.TryApprove(hwnd, out sendError);
                            if (sent) detail = (detail ?? sendError ?? "approval clicked") + " (attempt " + request.Attempt + ")";
                        }
                        if (sent)
                        {
                            Interlocked.Increment(ref pressCount);
                            LogEvent(request.Retry ? "press-retry" : "press", request.Agent, detail ?? ("Enter sent (attempt " + request.Attempt + ")"));
                        }
                        else
                        {
                            LogEvent("press-failed", request.Agent, (sendError ?? "no route") + " (attempt " + request.Attempt + ")");
                        }
                    }

                    UpdateStatusUi();
                    Thread.Sleep(PollMs);
                }
                catch (Exception ex)
                {
                    LogEvent("worker-error", null, ex.GetType().Name + ": " + ex.Message);
                    Thread.Sleep(1000);
                }
            }
        }

        private static bool IsTerminalAgent(AgentWait agent)
        {
            return agent != null && !string.IsNullOrEmpty(agent.Kind) &&
                agent.Kind.Equals("terminal", StringComparison.OrdinalIgnoreCase);
        }

        private void ReportCliError(string error)
        {
            DateTime now = DateTime.UtcNow;
            if (error == lastCliError && (now - lastCliErrorAt).TotalSeconds < 30) return;
            lastCliError = error;
            lastCliErrorAt = now;
            LogEvent("cli-error", null, error);
        }

        private void ClearCliError()
        {
            if (lastCliError != null)
            {
                lastCliError = null;
                LogEvent("cli-ok", null, "orca agent list is responding");
            }
        }

        private void LogEvent(string action, AgentWait agent, string detail)
        {
            DateTime now = DateTime.Now;
            string timeText = now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            string name = agent != null ? agent.DisplayName : "";
            string workspace = agent != null ? (agent.Workspace ?? "") : "";
            string state = agent != null ? (agent.State ?? "") : "";
            string safeDetail = (detail ?? "").Replace("\r", " ").Replace("\n", " ");
            string line = timeText + "\t" + action + "\t" + OneLine(name) + "\t" + OneLine(workspace) + "\t" + state + "\t" + safeDetail;
            try
            {
                lock (logLock)
                {
                    Paths.EnsureHome();
                    File.AppendAllText(Paths.LogPath, line + "\n", new UTF8Encoding(false));
                }
            }
            catch
            {
            }

            if (!IsHandleCreated || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    gridLog.Rows.Insert(0, timeText, action, name, workspace, state, safeDetail);
                    while (gridLog.Rows.Count > 300)
                    {
                        gridLog.Rows.RemoveAt(gridLog.Rows.Count - 1);
                    }
                });
            }
            catch
            {
            }
        }

        private static string OneLine(string value)
        {
            if (value == null) return "";
            return value.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
        }

        private void UpdateTrayText()
        {
            if (trayEnabledItem != null)
            {
                trayEnabledItem.Text = workerEnabled ? "Pause auto-press Enter" : "Resume auto-press Enter";
            }
            if (trayIcon != null)
            {
                string tip = "OrcaEnter: " + (dryRun ? "dry-run" : (workerEnabled ? "ON" : "PAUSED"));
                if (tip.Length > 63) tip = tip.Substring(0, 63);
                trayIcon.Text = tip;
            }
            if (overlay != null && !overlay.IsDisposed)
            {
                string text = dryRun
                    ? "OrcaEnter DRY-RUN - " + pressCount + " would-press"
                    : (workerEnabled ? "OrcaEnter ON - " + pressCount + " approvals" : "OrcaEnter PAUSED");
                overlay.SetState(text, workerEnabled ? "Pause" : "Resume");
            }
        }

        private void UpdateStatusUi()
        {
            if (!IsHandleCreated || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    string cli = OrcaCli.FindCli();
                    string state = dryRun ? "DRY-RUN" : (workerEnabled ? "ON" : "PAUSED");
                    string status = "State: " + state +
                        " | Pending prompts: " + pendingCount +
                        " | Approvals sent: " + pressCount +
                        " | CLI: " + (cli ?? "not found");
                    statusLabel.Text = status;
                    lblStatus.Text = status;
                    if (!workerEnabled) lblStatus.Text = "State: PAUSED | watcher idle";
                    UpdateTrayText();
                });
            }
            catch
            {
            }
        }
    }
}
