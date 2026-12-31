using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StillMouse
{
    internal static partial class TestRunner
    {
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point pt);

        // A target window on the private desktop, directly under the badge.
        // No SendInput, SetCursorPos or other global input calls.
        sealed class Receiver : Form
        {
            internal int Moves, Downs, Ups, Wheel, SideWheel;
            internal bool Armed;
            protected override void WndProc(ref Message m)
            {
                if (Armed)
                {
                    switch (m.Msg)
                    {
                        case 0x200: ++Moves; return;
                        case 0x201: ++Downs; return;
                        case 0x202: ++Ups; return;
                        case 0x20A: ++Wheel; return;
                        case 0x20E: ++SideWheel; return;
                    }
                }
                base.WndProc(ref m);
            }
        }

        static IntPtr XY(int x, int y)
        {
            return new IntPtr((x & 0xffff) | (y << 16));
        }

        static void CheckDelivery(StillWindow f, MockHook hook, Receiver target)
        {
            Point pt = new Point(f.Left + f.Width / 2, f.Top + f.Height / 2);
            IntPtr hit = WindowFromPoint(pt);
            Assert(hit == target.Handle, "Windows hit test through the paused bar");
            Point local = target.PointToClient(pt);
            target.Moves = target.Downs = target.Ups = target.Wheel = target.SideWheel = 0;
            target.Armed = true;
            foreach (int msg in new[] { 0x200, 0x201, 0x202, 0x20A, 0x20E })
            {
                bool wheel = msg == 0x20A || msg == 0x20E;
                int data = wheel ? 120 << 16 : 0;
                Assert(!hook.Filter(0, msg, 1, data), "Windows-injected message passed " + msg);
                SendMessageW(target.Handle, msg, new IntPtr(data), wheel ? XY(pt.X,pt.Y) : XY(local.X,local.Y));
            }
            target.Armed = false;
            Assert(target.Moves == 1 && target.Downs == 1 && target.Ups == 1 &&
                   target.Wheel == 1 && target.SideWheel == 1, "target received motion, click and both scrolls");
            Assert(hook.Installs == 1 && !hook.Disposed && f.Current == View.Holding, "uninterrupted pause");
            Assert(hook.Filter(0, 0x200, 0, 0), "physical movement still paused");
        }

        static void Drag(Control handle, int dx, int dy)
        {
            int x = handle.Width / 2, y = handle.Height / 2;
            var end = handle.PointToScreen(new Point(x+dx, y+dy));
            SendMessageW(handle.Handle, 0x201, new IntPtr(1), XY(x, y));
            SendMessageW(handle.Handle, 0x200, new IntPtr(1), XY(x+dx, y+dy));
            var final = handle.PointToClient(end);
            SendMessageW(handle.Handle, 0x202, IntPtr.Zero, XY(final.X, final.Y));
        }

        static void MoveChecks(StillWindow f, Preferences prefs, ref MockHook next)
        {
            var handle = (MovePad)f.Controls["Move"];
            var size = (Button)f.Controls["BarSize"];
            var action = (Button)f.Controls["Action"];
            var work = Screen.PrimaryScreen.WorkingArea;
            using (var target = new Receiver { StartPosition = FormStartPosition.Manual,
                FormBorderStyle = FormBorderStyle.None, Bounds = work, ShowInTaskbar = false })
            {
                target.Show();
                for (int small = 0; small < 2; small++)
                {
                    bool compact = small == 1;
                    if (compact) size.PerformClick();
                    CheckControls(f, compact);
                    Rectangle start = f.Bounds;
                    Drag(handle, 2, 1);
                    Expect(f, View.Choose);
                    handle.PerformClick();
                    Assert(f.Bounds == start, "slight drift opens picker, no move");
                    Drag(handle, -117, -141);
                    Assert(f.Left == start.Left - 117 && f.Top == start.Top - 141, "free two-axis drag");
                    Assert(f.Current == View.Ready && prefs.Position.HasValue && !handle.Tracking, "drag ends safely");
                    Rectangle moved = f.Bounds;
                    size.PerformClick();
                    CheckControls(f, !compact);
                    size.PerformClick();
                    Assert(f.Bounds == moved, "free placement survives resize round trip");
                    SendMessageW(handle.Handle, 0x201, new IntPtr(1), XY(14,14));
                    SendMessageW(handle.Handle, 0x1F, IntPtr.Zero, IntPtr.Zero);
                    Assert(!handle.Tracking && f.Bounds == moved, "cancelled drag clears capture");
                    Drag(handle, -9000, -9000);
                    Assert(work.Contains(f.Bounds) && f.Left < work.Left + 40 && f.Top < work.Top + 40,
                        "drag clamps at top left");
                    Drag(handle, 9000, 9000);
                    Assert(f.Bounds == start, "drag clamps at bottom right");
                    next = new MockHook();
                    action.PerformClick();
                    Expect(f, View.Holding);
                    var held = f.Bounds;
                    CheckDelivery(f, next, target);
                    for (int i = 0; i < 4; ++i)
                    {
                        Point prior = f.Location;
                        SendMessageW(f.Handle, 0x312, new IntPtr(0x249 + i), IntPtr.Zero);
                        Assert(f.Location != prior && f.Size == held.Size && work.Contains(f.Bounds),
                            "paused movement in bounds " + i);
                        CheckDelivery(f, next, target);
                    }
                    Assert(f.Bounds == held, "equal opposite moves return exactly");
                    var center = new Point(work.Left + work.Width / 2, work.Top + work.Height / 2);
                    f.CenterOn(center);
                    Assert(f.Left + f.Width / 2 == center.X && f.Top + f.Height / 2 == center.Y, "center on point");
                    CheckDelivery(f, next, target);
                    foreach (int dir in new[] { 0, 1, 2, 3 })
                    {
                        for (int n = 0; n < 100; n++)
                        {
                            SendMessageW(f.Handle, 0x312, new IntPtr(0x249 + dir), IntPtr.Zero);
                            if (n % 10 == 0) Application.DoEvents();
                        }
                        Assert(work.Contains(f.Bounds), "repeated movement clamps at each edge");
                    }
                    SendMessageW(f.Handle, 0x312, new IntPtr(0x24D), IntPtr.Zero);
                    Assert(work.Contains(f.Bounds), "pointer placement command remains in bounds");
                    f.CenterOn(center);
                    Rectangle free = f.Bounds;
                    SendMessageW(f.Handle, 0x312, new IntPtr(0x248), IntPtr.Zero);
                    CheckDelivery(f, next, target);
                    SendMessageW(f.Handle, 0x312, new IntPtr(0x248), IntPtr.Zero);
                    Assert(f.Bounds == free, "free paused position survives resizing");
                    CheckDelivery(f, next, target);
                    Assert(next.Filter(0, 0x201, 0, 0) && next.Filter(0, 0x202, 0, 0) &&
                           !next.Filter(0, 0x200, 0, 0), "resume press and release consumed, movement returns");
                    Expect(f, View.Ready);
                    CheckControls(f, compact);
                    Rectangle ready = f.Bounds;
                    SendMessageW(f.Handle, 0x312, new IntPtr(0x249), IntPtr.Zero);
                    Assert(f.Bounds == ready, "no stale movement command after resume");
                    handle.PerformClick();
                    ((Button)f.Controls["Corner3"]).PerformClick();
                    Assert(f.Bounds == start && !prefs.Position.HasValue, "corner preset replaces free placement");
                }
                size.PerformClick();
            }
        }

        static void CheckSavedPlacement()
        {
            string file = Path.GetFullPath(@"Build\position-test.txt");
            File.WriteAllLines(file, new[] { "3", "switch-tested-v1" });
            var prefs = new Preferences(file);
            Assert(prefs.Verified && !prefs.Position.HasValue && prefs.Corner == 3, "legacy preferences");
            using (var signal = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset))
            {
                using (var f = new StillWindow(signal, prefs, () => new MockHook()))
                {
                    f.Show();
                    CheckControls(f, true);
                    ((Button)f.Controls["BarSize"]).PerformClick();
                    Drag(f.Controls["Move"], -125, -110);
                    f.Close();
                }
                var saved = new Preferences(file);
                Assert(saved.Verified && saved.Position.HasValue && saved.Position == prefs.Position, "saved placement");
                using (var f = new StillWindow(signal, saved, () => new MockHook()))
                {
                    f.Show();
                    CheckControls(f, true);
                    Assert(f.Controls["Action"].Text == "Pause mouse", "compact restart keeps switch test");
                    f.Close();
                }
                foreach (var work in new[] { new Rectangle(-1600, -80, 1600, 900), new Rectangle(0, 0, 640, 480) })
                {
                    var size = new Size(459, 213);
                    var travel = StillWindow.Travel(work, size, 12);
                    var p = StillWindow.ResolvePosition(travel, saved.Position.Value);
                    Assert(work.Contains(new Rectangle(p, size)), "adjusted work area clamps saved location");
                }
            }
            File.WriteAllLines(file, new[] { "1", "switch-tested-v1", "-5", "bad" });
            var invalid = new Preferences(file);
            Assert(!invalid.Position.HasValue && invalid.Corner == 1 && invalid.Verified, "invalid position safely ignored");
        }
    }
}
