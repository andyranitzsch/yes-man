using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace ClaudeGate
{
    internal static class EnterSender
    {
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const ushort VK_RETURN = 0x0D;
        private const int SW_SHOW = 5;
        private const int SW_RESTORE = 9;

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        public static IntPtr FindOrcaWindow()
        {
            var candidates = new List<IntPtr>();
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd)) return true;
                int len = GetWindowTextLength(hWnd);
                if (len <= 0) return true;
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                string processName;
                try
                {
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        processName = p.ProcessName;
                    }
                }
                catch
                {
                    return true;
                }
                if (!processName.Equals("Orca", StringComparison.OrdinalIgnoreCase)) return true;
                var sb = new System.Text.StringBuilder(len + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                string title = sb.ToString();
                if (title.IndexOf("Orca", StringComparison.OrdinalIgnoreCase) >= 0) candidates.Add(hWnd);
                return true;
            }, IntPtr.Zero);
            if (candidates.Count == 0) return IntPtr.Zero;
            return candidates[0];
        }

        /// <summary>Brings Orca to the foreground, confirms Orca owns the foreground, then sends Enter.</summary>
        public static bool PressEnter(IntPtr hwnd, out string error)
        {
            error = null;
            if (hwnd == IntPtr.Zero)
            {
                error = "Orca window not found";
                return false;
            }
            try
            {
                uint targetPid;
                GetWindowThreadProcessId(hwnd, out targetPid);

                IntPtr foreground = GetForegroundWindow();
                if (foreground != hwnd)
                {
                    uint fgPid;
                    uint fgThread = GetWindowThreadProcessId(foreground, out fgPid);
                    uint currentThread = GetCurrentThreadId();
                    bool attached = false;
                    try
                    {
                        if (fgThread != 0 && fgThread != currentThread)
                        {
                            attached = AttachThreadInput(currentThread, fgThread, true);
                        }
                        ShowWindow(hwnd, IsIconic(hwnd) ? SW_RESTORE : SW_SHOW);
                        BringWindowToTop(hwnd);
                        SetForegroundWindow(hwnd);
                        SetFocus(hwnd);
                    }
                    finally
                    {
                        if (attached) AttachThreadInput(currentThread, fgThread, false);
                    }
                    Thread.Sleep(150);
                }

                IntPtr now = GetForegroundWindow();
                uint nowPid;
                GetWindowThreadProcessId(now, out nowPid);
                if (nowPid != targetPid)
                {
                    error = "refused to send Enter: Orca is not the foreground window";
                    return false;
                }

                INPUT[] inputs = new INPUT[2];
                inputs[0].type = INPUT_KEYBOARD;
                inputs[0].u.ki.wVk = VK_RETURN;
                inputs[0].u.ki.wScan = 0;
                inputs[0].u.ki.dwFlags = 0;
                inputs[0].u.ki.time = 0;
                inputs[0].u.ki.dwExtraInfo = IntPtr.Zero;

                inputs[1].type = INPUT_KEYBOARD;
                inputs[1].u.ki.wVk = VK_RETURN;
                inputs[1].u.ki.wScan = 0;
                inputs[1].u.ki.dwFlags = KEYEVENTF_KEYUP;
                inputs[1].u.ki.time = 0;
                inputs[1].u.ki.dwExtraInfo = IntPtr.Zero;

                uint sent = SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
                if (sent != 2)
                {
                    error = "SendInput failed: win32 error " + Marshal.GetLastWin32Error();
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }
    }
}

