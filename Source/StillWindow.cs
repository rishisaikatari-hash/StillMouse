using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StillMouse
{
    internal enum View { Ready, Choose, Starting, Trial, Pressed, Holding, Retry, Failed }

    internal sealed class StillWindow : Form
    {
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr window, int index);
        [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr window, int index, int value);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr h, int flags);
        [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int key, ref int val, int size);

        readonly System.Threading.EventWaitHandle reopen;
        readonly Preferences prefs;
        readonly Func<IMouseHook> newHook;
        readonly Timer pulse = new Timer();
        readonly ToolTip tip = new ToolTip() { ShowAlways = true };
        readonly Pad action = new Pad(Glyph.Pause, "Pause mouse", true);
        readonly Pad sizeButton = new Pad(Glyph.Smaller, "Make bar smaller", false);
        readonly MovePad place;
        readonly Pad exit = new Pad(Glyph.Close, "Close StillMouse", false);
        readonly Pad[] corners = new Pad[4];
        MouseSession session;
        View view;
        float zoom;
        bool wts, hotKey, through, loaded;
        bool compact = true;
        bool sizeKeyRegistered, positionChanged;
        readonly bool[] moveKeys = new bool[5];
        int remaining;
        const int UnlockKey = 0x247;
        const int SizeKey = 0x248;
        const int MoveKey = 0x249; // Left, Up, Right, Down, then P
        const int MoveStep = 64;
        const int PaneWidth = 306;
        const int CompactWidth = 266, CompactHeight = 56;
        const int BadgeWidth = 164, BadgeHeight = 48;
        internal View Current { get { return view; } }
        internal int SizeKeyError { get; private set; }

        internal StillWindow(System.Threading.EventWaitHandle signal, Preferences settings,
                             Func<IMouseHook> factory)
        {
            reopen = signal;
            prefs = settings;
            newHook = factory;
            place = new MovePad(MoveBar);
            Text = "StillMouse";
            AccessibleName = Text;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            ResizeRedraw = true;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Art.Ink;
            ForeColor = Art.White;
            KeyPreview = true;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            action.Name = "Action";
            sizeButton.Name = "BarSize";
            place.Name = "Move";
            exit.Name = "Exit";
            Controls.AddRange(new Control[] { action, sizeButton, place, exit });
            action.Click += OnAction;
            sizeButton.Click += delegate { ToggleSize(); };
            place.Click += delegate { ShowView(view == View.Choose ? View.Ready : View.Choose); };
            exit.Click += delegate { Close(); };
            tip.SetToolTip(exit, "Close StillMouse");
            string[] names = { "Top left", "Top right", "Bottom left", "Bottom right" };
            for (int i = 0; i < names.Length; i++)
            {
                int destination = i;
                var p = new Pad(Glyph.Corner, names[i], false);
                corners[i] = p;
                p.Name = "Corner" + i;
                p.TabIndex = i + 4;
                p.Click += delegate
                {
                    prefs.Corner = destination;
                    prefs.Position = null;
                    prefs.Save();
                    positionChanged = false;
                    ShowView(View.Ready);
                };
                Controls.Add(p);
            }
            action.TabIndex = 0;
            sizeButton.TabIndex = 1;
            place.TabIndex = 2;
            exit.TabIndex = 3;
            pulse.Interval = 50;
            pulse.Tick += OnPulse;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            loaded = true;
            int rounded = 2; // DWMWCP_ROUND, ignored on older systems
            DwmSetWindowAttribute(Handle, 33, ref rounded, 4);
            wts = WTSRegisterSessionNotification(Handle, 0);
            Relayout();
            pulse.Start();
        }

        void Relayout()
        {
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            float scale = Math.Max(1, GetDpiForWindow(Handle) / 96f);
            scale = Math.Min(scale, Math.Min(work.Width / (PaneWidth + 16f), work.Height / 182f));
            ShowView(view, scale, work);
        }

        void ShowView(View mode) { ShowView(mode, zoom, Screen.PrimaryScreen.WorkingArea); }

        // Normalizing the available travel keeps corners pinned and free
        // placements reachable when the panel or working area changes size.
        internal static Rectangle Travel(Rectangle work, Size panel, int inset)
        {
            int dx = Math.Max(0, work.Width - panel.Width);
            int dy = Math.Max(0, work.Height - panel.Height);
            int mx = Math.Min(dx / 2, inset), my = Math.Min(dy / 2, inset);
            return new Rectangle(work.Left + mx, work.Top + my, dx - 2 * mx, dy - 2 * my);
        }

        internal static Point ResolvePosition(Rectangle travel, Point relative)
        {
            return new Point(travel.X + (int)Math.Round(relative.X * (double)travel.Width / Preferences.Range),
                             travel.Y + (int)Math.Round(relative.Y * (double)travel.Height / Preferences.Range));
        }

        static int Relative(int requested, int start, int distance)
        {
            if (distance == 0) return 0;
            double span = Math.Max(0, Math.Min(distance, (double)requested - start));
            return (int)Math.Round(span * Preferences.Range / distance);
        }

        void MoveBar(Point requested)
        {
            if (view != View.Ready && view != View.Retry && view != View.Failed && view != View.Holding) return;
            Rectangle travel = Travel(Screen.PrimaryScreen.WorkingArea, Size, Px(8));
            var relative = new Point(Relative(requested.X, travel.X, travel.Width),
                                     Relative(requested.Y, travel.Y, travel.Height));
            Point next = ResolvePosition(travel, relative);
            if (next == Location) return;
            prefs.Position = relative;
            positionChanged = true;
            // Move the window only. Do not refresh the hook or activate the bar.
            Location = next;
        }

        internal void CenterOn(Point at)
        {
            MoveBar(new Point(at.X - Width / 2, at.Y - Height / 2));
        }

        void MovePaused(int index)
        {
            if (view != View.Holding || index < 0 || index >= moveKeys.Length || !moveKeys[index]) return;
            int step = Px(MoveStep);
            switch (index)
            {
                case 0: MoveBar(new Point(Left - step, Top)); break;
                case 1: MoveBar(new Point(Left, Top - step)); break;
                case 2: MoveBar(new Point(Left + step, Top)); break;
                case 3: MoveBar(new Point(Left, Top + step)); break;
                case 4: CenterOn(Cursor.Position); break;
            }
        }

        void ToggleSize()
        {
            if (view != View.Ready && view != View.Holding) return;
            compact = !compact;
            ShowView(view);
        }

        void ShowView(View mode, float scale, Rectangle work)
        {
            place.StopTracking();
            view = mode;
            zoom = scale;
            bool choosing = mode == View.Choose;
            bool holding = mode == View.Holding;
            bool trial = mode == View.Trial;
            bool passive = holding || trial || mode == View.Pressed;
            // The setup countdown and corner picker always keep their instructions.
            bool row = compact && (mode == View.Ready || mode == View.Starting || mode == View.Pressed);
            if (!holding) SetThrough(false);
            SuspendLayout();
            try
            {
                int width = holding && compact ? BadgeWidth : row ? CompactWidth : PaneWidth;
                int height = holding ? (compact ? BadgeHeight : 78) :
                             row ? CompactHeight : choosing ? 166 : 142;
                int w = Px(width), h = Px(height);
                var panel = new Size(w, h);
                Point anchor = prefs.Position ?? new Point((prefs.Corner & 1) * Preferences.Range,
                                                          (prefs.Corner >> 1) * Preferences.Range);
                Bounds = new Rectangle(ResolvePosition(Travel(work, panel, Px(8)), anchor), panel);
                action.LayoutMode = row ? ActionLayout.Row :
                    holding && compact ? ActionLayout.Badge : ActionLayout.Full;
                if (holding)
                {
                    int inset = compact ? 3 : 4;
                    Position(action, inset, inset, width - 2 * inset, height - 2 * inset);
                }
                else if (row) Position(action, 6, 6, width - 156, 44);
                else Position(action, 10, 52, PaneWidth - 20, 80);
                int top = row ? 6 : 4;
                Position(sizeButton, width - 146, top, 44, 44);
                Position(place, width - 98, top, 44, 44);
                Position(exit, width - 50, top, 44, 44);
                action.Visible = !choosing;
                sizeButton.Visible = mode == View.Ready;
                sizeButton.Symbol = compact ? Glyph.Larger : Glyph.Smaller;
                sizeButton.Caption(compact ? "Restore bar size" : "Make bar smaller", "");
                tip.SetToolTip(sizeButton, sizeButton.Text + "  •  Ctrl+Alt+Shift+M while paused");
                place.Visible = !passive && mode != View.Starting;
                exit.Visible = !holding;
                place.Symbol = choosing ? Glyph.Back : Glyph.Place;
                place.Cursor = choosing ? Cursors.Hand : Cursors.SizeAll;
                string hint = choosing ? "Back" : "Drag to move, or click to choose a corner";
                place.Caption(choosing ? "Back" : "Move button", hint);
                tip.SetToolTip(place, choosing ? "Back" : hint + "\nWhile paused, use Ctrl+Alt+Shift + an arrow key");
                for (int i = 0; i < 4; i++)
                {
                    var p = corners[i];
                    Position(p, 10 + (i % 2) * 146, 52 + (i / 2) * 55, 140, 49);
                    p.Visible = choosing;
                    p.SelectedCorner = !prefs.Position.HasValue && i == prefs.Corner;
                    p.AccessibleDescription = p.SelectedCorner ? "Current position" : "Move here";
                }
                action.Symbol = passive ? Glyph.Play : mode == View.Starting ? Glyph.Wait : Glyph.Pause;
                switch (mode)
                {
                    case View.Holding: case View.Pressed:
                        action.Caption("Mouse paused", "Click anywhere to resume");
                        break;
                    case View.Trial:
                        Countdown();
                        break;
                    case View.Starting:
                        action.Caption("Pausing…", "Click again to resume");
                        break;
                    case View.Retry:
                        action.Caption("Test again", "Time’s up. Your mouse is free.");
                        break;
                    case View.Failed:
                        action.Caption("Try again", "Couldn’t pause. Mouse is free.");
                        break;
                    default:
                        if (prefs.Verified) action.Caption("Pause mouse", "Click again anywhere to resume");
                        else action.Caption("Test pause", "Auto-resumes after 15 seconds");
                        break;
                }
                Text = passive ? "StillMouse — Mouse paused" : "StillMouse";
                AccessibleName = Text;
                if (holding) SetThrough(true);
            }
            finally { ResumeLayout(false); }
            Invalidate(true);
        }

        int Px(int units) { return (int)Math.Round(units * zoom); }
        void Position(Pad pad, int x, int y, int w, int h)
        {
            pad.Zoom = zoom;
            pad.SetBounds(Px(x), Px(y), Px(w), Px(h));
        }

        void Countdown()
        {
            bool detected = session != null && session.SawEviacamMove;
            action.Caption("Mouse paused · " + remaining + "s", detected
                ? "eViacam blocked. Press switch."
                : "Press your switch to resume");
        }

        // Both paused sizes stay fully click-through. Only reserve positioning
        // shortcuts during the pause. No unmodified keyboard input is handled.
        void SetThrough(bool value)
        {
            if (through == value || !IsHandleCreated) return;
            const int GWL_EXSTYLE = -20, layers = 0x80000 | 0x20;
            int style = GetWindowLongW(Handle, GWL_EXSTYLE);
            SetWindowLongW(Handle, GWL_EXSTYLE, value ? style | layers : style & ~layers);
            if (value)
            {
                SetLayeredWindowAttributes(Handle, 0, 239, 2);
                sizeKeyRegistered = RegisterHotKey(Handle, SizeKey, 0x4007, 0x4D); // Ctrl+Alt+Shift+M
                SizeKeyError = sizeKeyRegistered ? 0 : Marshal.GetLastWin32Error();
                for (int i = 0; i < 4; ++i)
                    moveKeys[i] = RegisterHotKey(Handle, MoveKey + i, 0x7, (uint)Keys.Left + (uint)i);
                moveKeys[4] = RegisterHotKey(Handle, MoveKey + 4, 0x4007, (uint)Keys.P);
            }
            else
            {
                if (sizeKeyRegistered) UnregisterHotKey(Handle, SizeKey);
                sizeKeyRegistered = false;
                for (int i = 0; i < moveKeys.Length; ++i)
                {
                    if (moveKeys[i]) UnregisterHotKey(Handle, MoveKey + i);
                    moveKeys[i] = false;
                }
            }
            through = value;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (view == View.Holding || action.LayoutMode == ActionLayout.Row || zoom <= 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(zoom, zoom);
            Art.Logo(g, 16, 13, 26, false);
            Art.Label(g, view == View.Choose ? "Move button" : "StillMouse", Art.White, 17, true,
                      new RectangleF(50, 0, 155, 51), false);
        }

        void OnAction(object sender, EventArgs args)
        {
            if (session != null) { Restore(); return; }
            try
            {
                ShowView(View.Starting);
                // Backup release only. Never take Escape away from another app.
                hotKey = RegisterHotKey(Handle, UnlockKey, 0x4003, 0x55); // Ctrl+Alt+U
                session = new MouseSession(!prefs.Verified, newHook());
                session.Start();
            }
            catch
            {
                ReleaseMouse();
                ShowView(View.Failed);
            }
        }

        void OnPulse(object sender, EventArgs args)
        {
            if (place.Tracking)
                place.CheckDrag(GetAsyncKeyState(SystemInformation.MouseButtonsSwapped ? 2 : 1) < 0);
            if (reopen.WaitOne(0))
            {
                ReleaseMouse();
                if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
                TopMost = true;
                ShowView(View.Ready);
                BringToFront();
                return;
            }
            var active = session;
            if (active == null) return;
            if (!active.Heartbeat()) { ReleaseMouse(); ShowView(View.Ready); return; }
            switch (active.State)
            {
                case SessionState.Starting: return;
                case SessionState.Paused:
                    if (active.Trial)
                    {
                        remaining = active.Remaining;
                        if (view != View.Trial) ShowView(View.Trial);
                        else Countdown(); // Show detected eViacam motion immediately.
                    }
                    else if (view != View.Holding)
                    {
                        // Keep the button under the initial press until the
                        // physical release, then shrink to a passive indicator.
                        bool down = GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0 ||
                            GetAsyncKeyState(4) < 0 || GetAsyncKeyState(5) < 0 || GetAsyncKeyState(6) < 0;
                        if (!down) ShowView(View.Holding);
                        else if (view != View.Pressed) ShowView(View.Pressed);
                    }
                    return;
                case SessionState.Resumed:
                    // Motion is already free. Keep the worker alive long enough
                    // to eat the matching up, even when the switch is held.
                    session = null;
                    RemoveShortcut();
                    if (!prefs.Verified)
                    {
                        prefs.Verified = true;
                        prefs.Save();
                    }
                    ShowView(View.Ready);
                    return;
                default:
                    SessionState result = active.State;
                    ReleaseMouse();
                    ShowView(result == SessionState.TimedOut ? View.Retry :
                             result == SessionState.Failed ? View.Failed : View.Ready);
                    return;
            }
        }

        void RemoveShortcut()
        {
            if (hotKey && IsHandleCreated) UnregisterHotKey(Handle, UnlockKey);
            hotKey = false;
        }

        internal void ReleaseMouse()
        {
            var active = session;
            if (active != null) active.Cancel();
            session = null;
            RemoveShortcut();
            SetThrough(false);
        }

        void Restore()
        {
            ReleaseMouse();
            if (loaded && !Disposing && !IsDisposed) ShowView(View.Ready);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x21: // WM_MOUSEACTIVATE: leave Skydive or the editor focused.
                    m.Result = new IntPtr(3);
                    return;
                case 0x312:
                    if (m.WParam.ToInt32() == UnlockKey) { Restore(); return; }
                    if (m.WParam.ToInt32() == SizeKey && view == View.Holding) { ToggleSize(); return; }
                    MovePaused(m.WParam.ToInt32() - MoveKey);
                    break;
                case 0x1A: // WM_SETTINGCHANGE / SPI_SETWORKAREA, e.g. taskbar changes
                    if (m.WParam.ToInt32() == 0x2F && loaded && !Disposing)
                        BeginInvoke((Action)Relayout);
                    break;
                case 0x2B1: // session change (lock / disconnect / sign out)
                case 0x218: // power change
                case 0x11:  // end session
                    if (session != null && (m.Msg != 0x218 || m.WParam.ToInt32() == 4 ||
                        m.WParam.ToInt32() == 7 || m.WParam.ToInt32() == 18)) Restore();
                    break;
                case 0x7E: case 0x2E0: // display or DPI change
                    if (loaded && !Disposing)
                    {
                        Restore();
                        BeginInvoke((Action)Relayout);
                    }
                    break;
                case 5: // restore on minimize
                    if (m.WParam.ToInt32() == 1 && session != null) Restore();
                    break;
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && (session != null || view == View.Choose))
            {
                Restore();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            loaded = false;
            pulse.Stop();
            ReleaseMouse();
            // Never write settings on the input or movement path.
            if (positionChanged) prefs.Save();
            if (wts) WTSUnRegisterSessionNotification(Handle);
            wts = false;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ReleaseMouse();
                pulse.Dispose();
                tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
