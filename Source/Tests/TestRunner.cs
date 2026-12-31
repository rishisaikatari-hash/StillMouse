using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace StillMouse
{
    // The window tests use a separate, non-interactive desktop. They only send
    // messages directly to controls in the test, never to the system mouse.
    internal static partial class TestRunner
    {
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, uint flags, uint access, IntPtr sa);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, int id, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int index);

        sealed class MockHook : IMouseHook
        {
            internal bool Fail, Resume;
            internal volatile MouseFilter Filter;
            internal int Installs;
            internal volatile bool Disposed;
            public bool Install(MouseFilter filter)
            {
                Filter = filter;
                ++Installs;
                if (Fail) return false;
                if (Resume)
                {
                    filter(0, 0x201, 0, 0);
                    filter(0, 0x202, 0, 0);
                }
                return true;
            }
            public void Dispose() { Disposed = true; }
        }

        static int checks;
        static void Assert(bool success, string what)
        {
            if (!success) throw new Exception("Window check failed for " + what);
            ++checks;
        }

        static void Expect(StillWindow window, View expected, int timeout = 2500)
        {
            var limit = Stopwatch.StartNew();
            do
            {
                Application.DoEvents();
                if (window.Current == expected) break;
                Thread.Sleep(10);
            } while (limit.ElapsedMilliseconds < timeout);
            Assert(window.Current == expected, expected + " (found " + window.Current + ")");
        }

        static void Snapshot(StillWindow f, string name)
        {
            using (var img = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(img, new Rectangle(0, 0, f.Width, f.Height));
                img.Save(Path.Combine("Build", name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        static void DrawAt(StillWindow w, View mode, float zoom, string name)
        {
            var method = typeof(StillWindow).GetMethod("ShowView", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new Type[] { typeof(View), typeof(float), typeof(Rectangle) }, null);
            method.Invoke(w, new object[] { mode, zoom, new Rectangle(0,0,1920,1080) });
            Snapshot(w, name);
        }

        static Point Anchor(StillWindow f, int corner)
        {
            return new Point((corner & 1) == 0 ? f.Left : f.Right, (corner & 2) == 0 ? f.Top : f.Bottom);
        }

        static void CheckControls(StillWindow f, bool compact)
        {
            Assert(f.TopMost && f.Visible && f.WindowState == FormWindowState.Normal &&
                   Screen.PrimaryScreen.WorkingArea.Contains(f.Bounds), "visible bar inside work area");
            string[] names = { "Action", "BarSize", "Move", "Exit" };
            for (int i = 0; i < names.Length; ++i)
            {
                Control pad = f.Controls[names[i]];
                Assert(pad.Visible && pad.Enabled && f.ClientRectangle.Contains(pad.Bounds) &&
                       pad.Height >= 40 && pad.Width >= 40, names[i] + " remains usable");
                for (int j = 0; j < i; ++j)
                    Assert(!pad.Bounds.IntersectsWith(f.Controls[names[j]].Bounds), "separate targets");
            }
            Assert(f.Controls["BarSize"].AccessibleName == (compact ? "Restore bar size" : "Make bar smaller"),
                   "accessible resize action");
        }

        static void CheckPassive(StillWindow f, MockHook hook, int corner, Point anchor)
        {
            Assert(f.Current == View.Holding && f.Text.Contains("Mouse paused") && f.Visible &&
                   f.WindowState == FormWindowState.Normal && f.TopMost, "visible paused bar");
            Assert(Anchor(f, corner) == anchor && Screen.PrimaryScreen.WorkingArea.Contains(f.Bounds), "paused corner");
            Assert(hook.Installs == 1 && !hook.Disposed, "same active hook");
            Assert((GetWindowLongW(f.Handle, -20) & 0x80020) == 0x80020, "click-through while paused");
            Assert(SendMessageW(f.Handle, 0x21, IntPtr.Zero, IntPtr.Zero).ToInt32() == 3,
                   "no mouse activation");
            Control action = f.Controls["Action"];
            Assert(action.Visible && action.Text == "Mouse paused" &&
                   action.AccessibleDescription == "Click anywhere to resume", "paused instructions");
            Assert(!f.Controls["BarSize"].Visible, "no misleading click target on the indicator");
            Assert(hook.Filter(0, 0x200, 0, 0), "physical movement still suppressed");
            Assert(hook.Filter(0, 0x200, 1, 0, 69), "eViacam movement suppressed");
            foreach (int msg in new[] { 0x200, 0x201, 0x202, 0x20A, 0x20E })
                Assert(!hook.Filter(0, msg, 1, 0), "injected input passes " + msg);
        }

        static void SizeChecks(StillWindow f, Preferences pref, ref MockHook next)
        {
            var size = (Button)f.Controls["BarSize"];
            var action = (Button)f.Controls["Action"];
            var place = (Button)f.Controls["Move"];
            var registered = typeof(StillWindow).GetField("sizeKeyRegistered", BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < 4; ++i)
            {
                place.PerformClick();
                ((Button)f.Controls["Corner" + i]).PerformClick();
                Rectangle normal = f.Bounds;
                Point anchor = Anchor(f, i);
                CheckControls(f, false);
                size.PerformClick();
                Rectangle row = f.Bounds;
                CheckControls(f, true);
                Assert(row.Width < normal.Width && row.Height < normal.Height && Anchor(f, i) == anchor,
                       "smaller in same corner");
                place.PerformClick();
                Expect(f, View.Choose);
                Assert(f.Controls["Corner" + i].Visible && place.AccessibleName == "Back", "picker from compact");
                place.PerformClick();
                Assert(f.Bounds == row && pref.Corner == i, "back to compact");
                if (i == 3) Snapshot(f, "Compact");
                next = new MockHook();
                action.PerformClick();
                Expect(f, View.Holding);
                // An already-paused copy on the interactive desktop can own M.
                // Leave it alone and exercise our own WM_HOTKEY handler directly.
                bool resizeBound = (bool)registered.GetValue(f);
                if (!resizeBound && i == 0) Console.WriteLine("Resize registration error " + f.SizeKeyError +
                    ". Testing the command by direct window message.");
                Assert(resizeBound || f.SizeKeyError == 1409, "resize shortcut registered or already in use");
                var moves = (bool[])typeof(StillWindow).GetField("moveKeys",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(f);
                for (int j = 0; j < moves.Length; ++j)
                    Assert(moves[j], "movement shortcut registered " + j);
                Rectangle badge = f.Bounds;
                if (i == 3) Snapshot(f, "CompactPaused");
                for (int turn = 0; turn < 4; ++turn)
                {
                    CheckPassive(f, next, i, anchor);
                    if (turn % 2 == 0) Assert(f.Bounds == badge, "compact dimensions stable");
                    else Assert(f.Width > badge.Width && f.Height > badge.Height, "full indicator");
                    SendMessageW(f.Handle, 0x312, new IntPtr(0x248), IntPtr.Zero);
                }
                if (i % 2 == 1) SendMessageW(f.Handle, 0x312, new IntPtr(0x248), IntPtr.Zero);
                CheckPassive(f, next, i, anchor);
                Assert(next.Filter(0, 0x201, 0, 0) && next.Filter(0, 0x202, 0, 0), "resume click eaten");
                Assert(!next.Filter(0, 0x200, 0, 0), "physical movement restored");
                Assert(!next.Filter(0, 0x200, 1, 0, 69), "eViacam movement restored");
                Expect(f, View.Ready);
                Assert(f.Bounds == (i % 2 == 0 ? row : normal), "chosen size survives resume");
                Assert(!(bool)registered.GetValue(f), "shortcut removed after resume");
                Assert(Array.TrueForAll(moves, bound => !bound), "move shortcuts released");
                if (i % 2 == 0) size.PerformClick();
                Assert(f.Bounds == normal && pref.Verified, "original layout restored exactly");
            }
            size.PerformClick();
            foreach (int dpi in new[] { 100, 125, 150, 200 })
            {
                DrawAt(f, View.Ready, dpi / 100f, "Compact" + dpi);
                DrawAt(f, View.Holding, dpi / 100f, "CompactPaused" + dpi);
            }
            DrawAt(f, View.Ready, 1.5f, "Compact150");
            size.PerformClick();
        }

        static void UiChecks()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var pref = new Preferences(null);
            var next = new MockHook();
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (var f = new StillWindow(signal, pref, delegate { return next; }))
            {
                f.Show();
                Expect(f, View.Ready);
                Console.WriteLine("Window at system scaling " + f.Width + " x " + f.Height);
                Assert(f.TopMost && Screen.PrimaryScreen.WorkingArea.Contains(f.Bounds), "position");
                var action = (Button)f.Controls["Action"];
                var place = (Button)f.Controls["Move"];
                var size = (Button)f.Controls["BarSize"];
                Assert(action.AccessibleName == "Test pause", "first use");
                CheckControls(f, true);
                var initial = f.Size;
                Snapshot(f, "CompactFirst");
                size.PerformClick();
                var original = f.Size;
                Assert(initial.Height < original.Height && initial.Width < original.Width, "compact startup");
                Snapshot(f, "First");
                size.PerformClick();
                Assert(f.Size == initial && action.AccessibleName == "Test pause", "compact test action");
                action.PerformClick();
                Expect(f, View.Trial);
                Assert(f.Size == original && action.Text.Contains("Mouse paused") &&
                       !size.Visible, "trial remains readable");
                Assert(next.Filter(0, 0x200, 1, 0, 69), "trial blocks eViacam");
                var timer = Stopwatch.StartNew();
                while (!action.AccessibleDescription.Contains("eViacam blocked") && timer.ElapsedMilliseconds < 1500)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                Assert(action.AccessibleDescription.Contains("eViacam blocked") && !pref.Verified,
                       "trial confirms head movement independently of switch");
                Snapshot(f, "Detected");
                Assert(next.Filter(0, 0x201, 0, 0) && next.Filter(0, 0x202, 0, 0),
                       "switch resumes eViacam trial without clicking");
                Expect(f, View.Ready);
                Assert(pref.Verified && action.Text == "Pause mouse", "eViacam and switch pass trial");
                pref.Verified = false; // Repeat setup with GlassOuse alone.
                size.PerformClick();
                place.PerformClick();
                Expect(f, View.Choose);
                Snapshot(f, "Position");
                for (int i = 0; i < 4; i++)
                {
                    if (i != 0) place.PerformClick();
                    ((Button)f.Controls["Corner" + i]).PerformClick();
                    Expect(f, View.Ready);
                    Assert(pref.Corner == i && Screen.PrimaryScreen.WorkingArea.Contains(f.Bounds), "move " + i);
                }
                // A press must be sufficient even if it never releases over us.
                SendMessageW(action.Handle, 0x201, new IntPtr(1), new IntPtr(10));
                Expect(f, View.Trial);
                Assert(!action.AccessibleDescription.Contains("eViacam blocked"), "fresh movement check each trial");
                Snapshot(f, "Trial");
                SendMessageW(action.Handle, 0x202, IntPtr.Zero, IntPtr.Zero);
                Assert(f.Current == View.Trial && !pref.Verified, "activating up");
                action.PerformClick();
                Expect(f, View.Ready);
                Assert(!pref.Verified, "UI click alone cannot qualify a hardware switch");
                action.PerformClick();
                action.PerformClick();
                Expect(f, View.Ready);
                next = new MockHook { Fail = true };
                action.PerformClick();
                Expect(f, View.Failed);
                Snapshot(f, "Error");
                next = new MockHook { Resume = true };
                action.PerformClick();
                Expect(f, View.Ready);
                Assert(pref.Verified && action.AccessibleName == "Pause mouse", "physical switch works without eViacam");
                Snapshot(f, "Ready");
                MoveChecks(f, pref, ref next);
                SizeChecks(f, pref, ref next);
                next = new MockHook();
                action.PerformClick();
                Expect(f, View.Holding);
                Assert((GetWindowLongW(f.Handle, -20) & 0x80020) == 0x80020, "passive overlay");
                Snapshot(f, "Paused");
                signal.Set();
                Expect(f, View.Ready);
                Assert((GetWindowLongW(f.Handle, -20) & 0x20) == 0, "reopen restores interaction");
                action.PerformClick();
                Expect(f, View.Holding);
                SendMessageW(f.Handle, 0x312, new IntPtr(0x247), IntPtr.Zero);
                Expect(f, View.Ready);
                action.PerformClick();
                Expect(f, View.Holding);
                SendMessageW(f.Handle, 0x2B1, new IntPtr(7), IntPtr.Zero);
                Expect(f, View.Ready);
                action.PerformClick();
                Expect(f, View.Holding);
                action.PerformClick();
                Expect(f, View.Ready);
                DrawAt(f, View.Ready, 1, "Normal100");
                DrawAt(f, View.Holding, 1, "Paused100");
                DrawAt(f, View.Trial, 1.25f, "Trial125");
                DrawAt(f, View.Ready, 1.5f, "Normal150");
                DrawAt(f, View.Holding, 1.5f, "Paused150");
                DrawAt(f, View.Ready, 2f, "Normal200");
                DrawAt(f, View.Retry, 1f, "Retry100");
                action.PerformClick();
                Expect(f, View.Holding);
                f.Close();
                Assert(f.IsDisposed, "closed while paused");
            }
            CheckSavedPlacement();
        }

        static void IsolatedWindowChecks(bool includeWorker)
        {
            string name = "StillMouseTest" + Guid.NewGuid().ToString("N");
            IntPtr desk = CreateDesktop(name,
                null, IntPtr.Zero, 0, 0x1FF, IntPtr.Zero);
            if (desk == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            Exception failure = null;
            var thread = new Thread((ThreadStart)delegate
            {
                try
                {
                    if (!SetThreadDesktop(desk)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    UiChecks();
                }
                catch (Exception ex) { failure = ex; }
            });
            // STA creates an OLE helper window before the thread can change desktops.
            thread.SetApartmentState(ApartmentState.MTA);
            thread.IsBackground = true;
            thread.Start();
            if (!thread.Join(35000)) throw new Exception("UI test stalled");
            try
            {
                if (failure != null) throw new Exception("Test desktop error", failure);
                ReleaseTests.Run(desk, name);
                Console.WriteLine("Isolated app passed compact startup, size, pause, movement, reopen and restart checks.");
                if (includeWorker)
                    Console.WriteLine("Worker and Windows hook checks passed: " + SessionTests.Run(desk));
            }
            finally { CloseDesktop(desk); }
        }

        static int Main(string[] args)
        {
            try
            {
                Console.WriteLine("Input logic checks passed: " + GateTests.Run());
                IsolatedWindowChecks(args.Length == 0 || args[0] != "--window");
                Console.WriteLine("Window checks passed: " + checks);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
