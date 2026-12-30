using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ClaudeGate
{
    /// <summary>Small always-on-top status pill with a pause/resume button; drag it anywhere.</summary>
    internal sealed class OverlayForm : Form
    {
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x2;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private readonly Label label;
        private readonly Button button;

        public OverlayForm(Action onToggle)
        {
            Text = "ClaudeGate";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(330, 40);
            BackColor = Color.FromArgb(15, 23, 42);
            Opacity = 0.94;

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - 16, area.Top + 16);

            button = new Button();
            button.Text = "Pause";
            button.Dock = DockStyle.Right;
            button.Width = 76;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = Color.FromArgb(30, 41, 59);
            button.ForeColor = Color.FromArgb(226, 232, 240);
            button.Cursor = Cursors.Hand;
            button.Click += delegate { if (onToggle != null) onToggle(); };

            label = new Label();
            label.Dock = DockStyle.Fill;
            label.ForeColor = Color.FromArgb(226, 232, 240);
            label.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Padding = new Padding(10, 0, 0, 0);
            label.Text = "ClaudeGate";
            label.Cursor = Cursors.SizeAll;
            label.MouseDown += OnDragMouseDown;
            MouseDown += OnDragMouseDown;

            Controls.Add(label);
            Controls.Add(button);
        }

        public void SetState(string text, string buttonText)
        {
            if (IsDisposed) return;
            label.Text = text;
            button.Text = buttonText;
        }

        private void OnDragMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
        }
    }
}

