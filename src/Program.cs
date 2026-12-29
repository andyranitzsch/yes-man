using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ClaudeGate
{
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool FreeConsole();

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0].Equals("hook", StringComparison.OrdinalIgnoreCase))
            {
                return HookMode.Run();
            }
            if (args.Length > 0 && args[0].Equals("--version", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("ClaudeGate 0.2.0");
                return 0;
            }
            if (args.Length > 0 && args[0].Equals("install", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    HookInstaller.Install(System.Windows.Forms.Application.ExecutablePath);
                    Console.WriteLine("Hook installed in " + Paths.ClaudeSettingsPath);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Install failed: " + ex.Message);
                    return 1;
                }
            }
            if (args.Length > 0 && args[0].Equals("uninstall", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    HookInstaller.Uninstall();
                    Console.WriteLine("Hook removed from " + Paths.ClaudeSettingsPath);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Uninstall failed: " + ex.Message);
                    return 1;
                }
            }
            if (args.Length > 0 && args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("Settings: " + Paths.ClaudeSettingsPath);
                Console.WriteLine("Hook installed: " + (HookInstaller.IsInstalled() ? "yes" : "no"));
                return 0;
            }

            // Detach the tray process from any console so double-click launch does not leave one open.
            try { FreeConsole(); } catch { }

            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\ClaudeGateTray", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("ClaudeGate is already running in the system tray.", "ClaudeGate",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
            return 0;
        }
    }
}
