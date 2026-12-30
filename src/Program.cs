using System;
using System.Collections.Generic;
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
            if (args.Length > 0 && args[0].Equals("--scan", StringComparison.OrdinalIgnoreCase))
            {
                string error;
                List<AgentWait> waiting = OrcaCli.ListWaiting(out error);
                if (waiting == null)
                {
                    Console.Error.WriteLine(error ?? "scan failed");
                    return 1;
                }
                var rows = new List<object>();
                foreach (AgentWait agent in waiting)
                {
                    var row = new Dictionary<string, object>();
                    row["key"] = agent.Key;
                    row["state"] = agent.State;
                    row["agent"] = agent.Agent;
                    row["title"] = agent.Title;
                    row["workspace"] = agent.Workspace;
                    rows.Add(row);
                }
                Console.WriteLine(JsonUtil.ToCompact(new Dictionary<string, object> { { "waiting", rows } }));
                return 0;
            }
            if (args.Length > 0 && args[0].Equals("--version", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("ClaudeGate 0.3.0");
                return 0;
            }

            try { FreeConsole(); } catch { }

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                WriteCrash(e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                WriteCrash(e.ExceptionObject as Exception ?? new Exception("unknown unhandled exception"));
            };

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

        private static void WriteCrash(Exception exception)
        {
            try
            {
                Paths.EnsureHome();
                string text = DateTime.Now.ToString("o") + " " + (exception != null ? exception.ToString() : "unknown") + "\n";
                System.IO.File.AppendAllText(System.IO.Path.Combine(Paths.HomeDir, "crash.log"), text);
            }
            catch
            {
            }
        }
    }
}

