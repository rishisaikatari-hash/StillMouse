using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace StillMouse
{
    // Only the smoke build is allowed here. A private desktop isolates its
    // windows and hook, but named events are shared across desktops.
    internal static class ReleaseTests
    {
        const string SmokeSignal = @"Local\StillMouse.Smoke.994052";
        const string Shrink = "Make bar smaller", Expand = "Restore bar size";
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { internal int left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Startup
        {
            internal int cb;
            internal string reserved, desktop, title;
            internal int x, y, cx, cy, cols, rows, attr, flags;
            internal short show, padding;
            internal IntPtr bytes, stdIn, stdOut, stdErr;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Info
        {
            internal IntPtr process, thread;
            internal int pid, tid;
        }
        delegate bool EnumProc(IntPtr hwnd, IntPtr param);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern bool CreateProcessW(string app, string command, IntPtr pa, IntPtr ta,
            bool inherit, uint flags, IntPtr env, string dir, ref Startup startup, out Info pi);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint ms);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle, out int code);
        [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desktop, EnumProc p, IntPtr arg);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc p, IntPtr arg);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr hwnd, StringBuilder s, int max);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll", SetLastError=true)] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg,
            IntPtr wParam, IntPtr lParam, uint flags, uint ms, out IntPtr result);

        static Info Launch(string path, string name)
        {
            var si = new Startup { cb = Marshal.SizeOf(typeof(Startup)), desktop = name };
            Info p;
            if (!CreateProcessW(path, null, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero,
                    Path.GetDirectoryName(path), ref si, out p))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(p.thread);
            return p;
        }

        static string Caption(IntPtr window)
        {
            var sb = new StringBuilder(120);
            GetWindowTextW(window, sb, 120);
            return sb.ToString();
        }

        static Rectangle Bounds(IntPtr panel)
        {
            Rect rect;
            if (!GetWindowRect(panel, out rect)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom);
        }

        static bool Smaller(Size small, Size large)
        {
            return small.Width > 0 && small.Height > 0 && small != large &&
                   small.Width <= large.Width && small.Height <= large.Height;
        }

        static void Send(int testPid, IntPtr w, uint msg, int parameter = 0)
        {
            int owner;
            if (w == IntPtr.Zero || GetWindowThreadProcessId(w, out owner) == 0 || owner != testPid)
                throw new Exception("Refused to message a window outside the smoke process");
            IntPtr result;
            if (SendMessageTimeoutW(w, msg, new IntPtr(parameter), IntPtr.Zero, 2, 2000, out result) == IntPtr.Zero)
                throw new Exception("No response to the test window message " + msg);
        }

        static void Await(Func<bool> check, string step)
        {
            var t = Stopwatch.StartNew();
            while (t.ElapsedMilliseconds < 6000)
            {
                if (check()) return;
                Thread.Sleep(35);
            }
            throw new Exception("Release check failed at " + step);
        }

        static void CheckExit(Info process)
        {
            int status;
            if (WaitForSingleObject(process.process, 5000) != 0 ||
                    !GetExitCodeProcess(process.process, out status) || status != 0)
                throw new Exception("The test copy did not close cleanly");
        }

        static IntPtr FindPanel(IntPtr desktop, int testPid)
        {
            IntPtr panel = IntPtr.Zero;
            Await(delegate
            {
                EnumDesktopWindows(desktop, delegate(IntPtr h, IntPtr ignored)
                {
                    int pid;
                    GetWindowThreadProcessId(h, out pid);
                    if (pid == testPid && IsWindowVisible(h) && Caption(h) == "StillMouse")
                        panel = h;
                    return true;
                }, IntPtr.Zero);
                return panel != IntPtr.Zero;
            }, "finding the smoke panel");
            return panel;
        }

        static IntPtr FindButton(IntPtr panel, string label)
        {
            IntPtr button = IntPtr.Zero;
            Await(delegate
            {
                EnumChildWindows(panel, delegate(IntPtr h, IntPtr ignored)
                {
                    if (IsWindowVisible(h) && Caption(h) == label) button = h;
                    return true;
                }, IntPtr.Zero);
                return button != IntPtr.Zero;
            }, "finding the button " + label);
            return button;
        }

        static bool Paused(IntPtr panel)
        {
            const int layeredTransparent = 0x80000 | 0x20;
            return IsWindowVisible(panel) && Caption(panel).Contains("Mouse paused") &&
                (GetWindowLongW(panel, -20) & layeredTransparent) == layeredTransparent;
        }

        static void CheckMoves(int pid, IntPtr panel, string mode)
        {
            Rectangle start = Bounds(panel);
            string[] direction = { "left", "up", "right", "down" };
            for (int i = 0; i < direction.Length; ++i)
            {
                Rectangle before = Bounds(panel);
                Send(pid, panel, 0x312, 0x249 + i); // WM_HOTKEY on the smoke panel only
                Await(delegate
                {
                    Rectangle after = Bounds(panel);
                    int dx = after.X.CompareTo(before.X), dy = after.Y.CompareTo(before.Y);
                    return Paused(panel) && after.Size == start.Size &&
                        dx == (i == 0 ? -1 : i == 2 ? 1 : 0) &&
                        dy == (i == 1 ? -1 : i == 3 ? 1 : 0);
                }, mode + " paused move " + direction[i]);
            }
            Await(() => Bounds(panel) == start && Paused(panel), mode + " return to bottom right");
        }

        static void ClosePanel(Info process, IntPtr panel)
        {
            try
            {
                if (panel != IntPtr.Zero) Send(process.pid, panel, 0x10);
                CheckExit(process);
            }
            finally { CloseHandle(process.process); }
        }

        internal static void Run(IntPtr desktop, string name)
        {
            if (desktop == IntPtr.Zero || !name.StartsWith("StillMouseTest", StringComparison.Ordinal))
                throw new Exception("A private test desktop is required");
            var path = Path.GetFullPath(@"Build\Smoke.exe");
            var type = Assembly.ReflectionOnlyLoad(File.ReadAllBytes(path)).GetType("StillMouse.Program", true);
            var field = type.GetField("Signal", BindingFlags.Static | BindingFlags.NonPublic);
            if (field == null || !field.IsLiteral || (string)field.GetRawConstantValue() != SmokeSignal)
                throw new Exception("Smoke.exe was built without the private test signal");
            EventWaitHandle existing;
            if (EventWaitHandle.TryOpenExisting(SmokeSignal, out existing))
            {
                existing.Dispose();
                throw new Exception("Another smoke check is already running");
            }
            Info first = Launch(path, name);
            IntPtr panel = IntPtr.Zero;
            Size compact;
            try
            {
                panel = FindPanel(desktop, first.pid);
                IntPtr button = FindButton(panel, "Pause mouse");
                IntPtr size = FindButton(panel, Expand);
                compact = Bounds(panel).Size;
                Send(first.pid, size, 0xF5); // BM_CLICK
                Await(() => Caption(size) == Shrink && Smaller(compact, Bounds(panel).Size), "enlarging the compact bar");
                Size full = Bounds(panel).Size;
                Send(first.pid, size, 0xF5);
                Await(() => Caption(size) == Expand && Bounds(panel).Size == compact, "returning to compact size");

                Send(first.pid, button, 0x201);
                Send(first.pid, button, 0x202);
                Await(() => Paused(panel), "installing the isolated hook and click-through indicator");
                string paused = Caption(panel);
                Size held = Bounds(panel).Size;
                CheckMoves(first.pid, panel, "compact");
                Send(first.pid, panel, 0x312, 0x248); // WM_HOTKEY
                Await(() => Paused(panel) && Caption(panel) == paused && Smaller(held, Bounds(panel).Size),
                    "expanding while paused and click-through");
                Size enlarged = Bounds(panel).Size;
                CheckMoves(first.pid, panel, "large");

                Info second = Launch(path, name);
                try { CheckExit(second); }
                finally { CloseHandle(second.process); }
                Await(() => Caption(panel) == "StillMouse" && IsWindowVisible(size) &&
                    (GetWindowLongW(panel, -20) & 0x20) == 0, "reopening to cancel the pause");
                if (Caption(size) == Expand) Send(first.pid, size, 0xF5);
                Await(() => Caption(size) == Shrink && Bounds(panel).Size == full, "full size after reopen");
                Send(first.pid, button, 0x201);
                Send(first.pid, button, 0x202);
                Await(() => Paused(panel) && Bounds(panel).Size == enlarged, "second pause at large size");
            }
            finally { ClosePanel(first, panel); }

            panel = IntPtr.Zero;
            Info fresh = Launch(path, name);
            try
            {
                panel = FindPanel(desktop, fresh.pid);
                FindButton(panel, "Pause mouse");
                FindButton(panel, Expand);
                Await(() => Bounds(panel).Size == compact, "new process starts compact after closing enlarged");
            }
            finally { ClosePanel(fresh, panel); }
        }
    }
}
