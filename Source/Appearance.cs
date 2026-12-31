using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StillMouse
{
    internal enum Glyph { Pause, Play, Place, Close, Back, Corner, Wait, Smaller, Larger }
    internal enum ActionLayout { Full, Row, Badge }

    internal static class Art
    {
        internal static readonly Color Ink = Color.FromArgb(17, 37, 46);
        internal static readonly Color Mint = Color.FromArgb(125, 239, 199);
        internal static readonly Color Gold = Color.FromArgb(255, 214, 129);
        internal static readonly Color White = Color.FromArgb(245, 250, 250);
        internal static readonly Color Hover = Color.FromArgb(46, 72, 83);
        internal static readonly Color Tile = Color.FromArgb(33, 57, 68);

        internal static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right-d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right-d, r.Bottom-d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom-d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        internal static void Box(Graphics g, Color fill, float x, float y, float w, float h, float radius)
        {
            using (var path = Round(new RectangleF(x, y, w, h), radius))
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        }

        // Pixel sizes are given in device-independent units.
        internal static void Label(Graphics g, string text, Color color, float pixelSize,
                                   bool strong, RectangleF box, bool center)
        {
            using (var font = new Font("Segoe UI", pixelSize,
                         strong ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var fmt = new StringFormat(StringFormat.GenericTypographic))
            {
                fmt.FormatFlags |= StringFormatFlags.NoWrap;
                fmt.Alignment = center ? StringAlignment.Center : StringAlignment.Near;
                fmt.LineAlignment = StringAlignment.Center;
                g.DrawString(text, font, brush, box, fmt);
            }
        }

        // The same small pointer-and-pause symbol appears in the title and .exe.
        internal static void Logo(Graphics g, float x, float y, float size, bool tile)
        {
            var before = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(size / 64, size / 64);
            if (tile) Box(g, Ink, 0, 0, 64, 64, 15);
            if (!tile) { g.TranslateTransform(-10, -10); g.ScaleTransform(1.29f, 1.29f); }
            using (var cursor = new GraphicsPath())
            using (var b = new SolidBrush(Mint))
            using (var stroke = new Pen(Mint, 3) { LineJoin = LineJoin.Round })
            {
                cursor.AddPolygon(new PointF[] { new PointF(13, 12), new PointF(46, 36),
                    new PointF(32, 37), new PointF(39, 51), new PointF(31, 54),
                    new PointF(24, 40), new PointF(16, 49) });
                g.FillPath(b, cursor);
                g.DrawPath(stroke, cursor);
            }
            Box(g, White, 36, 11, 6, 15, 2);
            Box(g, White, 46, 11, 6, 15, 2);
            g.Restore(before);
        }

        internal static void Symbol(Graphics g, Glyph icon, float x, float y, Color color)
        {
            var state = g.Save();
            g.TranslateTransform(x, y);
            using (var pen = new Pen(color, 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round,
                                                       LineJoin = LineJoin.Round })
            using (var fill = new SolidBrush(color))
            {
                switch (icon)
                {
                    case Glyph.Smaller: case Glyph.Larger:
                        pen.Width = 2.7f;
                        g.DrawLine(pen, -8, 0, 8, 0);
                        if (icon == Glyph.Larger) g.DrawLine(pen, 0, -8, 0, 8);
                        break;
                    case Glyph.Close:
                        g.DrawLine(pen, -6, -6, 6, 6);
                        g.DrawLine(pen, 6, -6, -6, 6);
                        break;
                    case Glyph.Place:
                        for (int i = 0; i < 4; ++i)
                        {
                            g.DrawLine(pen, 0, 0, 0, -10);
                            g.DrawLines(pen, new Point[] { new Point(-4,-6), new Point(0,-10),
                                                            new Point(4,-6) });
                            g.RotateTransform(90);
                        }
                        break;
                    case Glyph.Back:
                        g.DrawLine(pen, -8, 0, 8, 0);
                        g.DrawLines(pen, new Point[] { new Point(-1,-7), new Point(-8,0), new Point(-1,7) });
                        break;
                    case Glyph.Pause:
                        Box(g, color, -9, -12, 6, 24, 2);
                        Box(g, color, 3, -12, 6, 24, 2);
                        break;
                    case Glyph.Play:
                        var points = new Point[] { new Point(-7,-10), new Point(10,0), new Point(-7,10) };
                        g.FillPolygon(fill, points);
                        g.DrawPolygon(pen, points);
                        break;
                    case Glyph.Wait:
                        g.DrawArc(pen, -10, -10, 20, 20, 20, 270);
                        break;
                }
            }
            g.Restore(state);
        }
    }

    // Retain Button's native accessibility action, Tab order and keyboard support.
    internal class Pad : Button
    {
        internal Glyph Symbol;
        internal string Detail = "";
        internal float Zoom = 1;
        internal bool SelectedCorner;
        internal bool Large;
        internal ActionLayout LayoutMode;
        bool over;

        internal Pad(Glyph icon, string name, bool large)
        {
            Symbol = icon;
            Large = large;
            BackColor = Art.Ink;
            ForeColor = Art.White;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true);
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.PushButton;
            Caption(name, "");
        }

        internal void Caption(string name, string detail)
        {
            if (Text == name && Detail == detail) return;
            Text = name;
            AccessibleName = name;
            AccessibleDescription = Detail = detail;
            Invalidate();
        }

        // Act on the press itself. A non-activating button cannot rely on
        // receiving a release after the pointer drifts outside its window.
        protected override void WndProc(ref Message m)
        {
            if (Large)
            {
                switch (m.Msg)
                {
                    case 0x201: case 0x203: case 0x204: case 0x206:
                    case 0x207: case 0x209: case 0x20B: case 0x20D:
                        OnClick(EventArgs.Empty);
                        m.Result = new IntPtr(1);
                        return;
                    case 0x202: case 0x205: case 0x208: case 0x20C:
                        m.Result = new IntPtr(1);
                        return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Art.Ink);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(Zoom, Zoom);
            float w = Width / Zoom, h = Height / Zoom;
            if (Large)
            {
                bool paused = Symbol == Glyph.Play;
                Color c = paused ? Art.Gold : over ? Color.FromArgb(153, 249, 216) : Art.Mint;
                Art.Box(g, c, 0, 0, w, h, LayoutMode == ActionLayout.Full ? 12 : 9);
                if (LayoutMode == ActionLayout.Full)
                {
                    Art.Symbol(g, Symbol, 28, h / 2, Art.Ink);
                    Art.Label(g, Text, Art.Ink, 21, true, new RectangleF(53, h / 2 - 26, w-55, 29), false);
                    Art.Label(g, Detail, Art.Ink, 14, false, new RectangleF(53, h / 2 + 3, w-55, 21), false);
                }
                else if (LayoutMode == ActionLayout.Badge)
                {
                    Art.Label(g, Text, Art.Ink, 15, true, new RectangleF(0, h / 2 - 19, w, 20), true);
                    Art.Label(g, Detail, Art.Ink, 12, false, new RectangleF(0, h / 2, w, 17), true);
                }
                else
                {
                    string label = paused ? "Paused" : Text;
                    Art.Label(g, label, Art.Ink, 15, true, new RectangleF(0, 0, w, h), true);
                }
            }
            else if (Symbol == Glyph.Smaller || Symbol == Glyph.Larger)
            {
                Art.Box(g, over ? Art.Hover : Art.Tile, 1, 1, w-2, h-2, 10);
                Art.Symbol(g, Symbol, w / 2, h / 2, Art.Mint);
            }
            else if (Symbol == Glyph.Corner)
            {
                Art.Box(g, SelectedCorner ? Art.Mint : over ? Art.Hover : Art.Tile, 0, 0, w, h, 9);
                Art.Label(g, Text, SelectedCorner ? Art.Ink : Art.White, 15, true,
                          new RectangleF(0, 0, w, h), true);
            }
            else
            {
                if (over) Art.Box(g, Art.Hover, 1, 1, w-2, h-2, 10);
                Art.Symbol(g, Symbol, w / 2, h / 2, Art.White);
            }
            if (Focused && ShowFocusCues)
            {
                using (var outline = Art.Round(new RectangleF(4,4,w-8,h-8), 7))
                using (var pen = new Pen(Large || SelectedCorner ? Art.Ink : Art.White, 2)
                         { DashStyle = DashStyle.Dot }) g.DrawPath(pen, outline);
            }
        }
    }

    // Only the four-arrow control handles dragging. Small head movements
    // during a tap should still open the original corner picker.
    internal sealed class MovePad : Pad
    {
        readonly Action<Point> move;
        bool tracking, dragged;
        Point start, origin;

        internal MovePad(Action<Point> moveBar) : base(Glyph.Place, "Move button", false)
        {
            move = moveBar;
        }

        Point ScreenPoint(Message m)
        {
            long xy = m.LParam.ToInt64();
            return PointToScreen(new Point(unchecked((short)xy), unchecked((short)(xy >> 16))));
        }

        void Follow(Point screen)
        {
            int dx = screen.X - start.X, dy = screen.Y - start.Y;
            if (!dragged && Math.Max(Math.Abs(dx), Math.Abs(dy)) < 8 * Zoom) return;
            dragged = true;
            move(new Point(origin.X + dx, origin.Y + dy));
        }

        internal void StopTracking()
        {
            if (!tracking) return;
            tracking = false;
            if (Capture) Capture = false;
        }

        // A non-activating window may lose move messages outside its bounds.
        // Only check the pointer while a deliberate drag is in progress.
        internal bool Tracking { get { return tracking; } }

        internal void CheckDrag(bool pressed)
        {
            if (!tracking) return;
            if (Symbol != Glyph.Place || !Visible || !pressed)
                StopTracking();
            else Follow(Cursor.Position);
        }

        protected override void WndProc(ref Message m)
        {
            if (Symbol == Glyph.Place && (m.Msg == 0x201 || m.Msg == 0x203))
            {
                start = ScreenPoint(m);
                origin = Parent.Location;
                dragged = false;
                tracking = true;
                Capture = true;
                return;
            }
            if (tracking)
            {
                if (m.Msg == 0x200 && (m.WParam.ToInt64() & 1) != 0)
                {
                    Follow(ScreenPoint(m));
                    return;
                }
                if (m.Msg == 0x202)
                {
                    Follow(ScreenPoint(m));
                    bool tap = !dragged;
                    StopTracking();
                    if (tap) OnClick(EventArgs.Empty);
                    return;
                }
                if (m.Msg == 0x215 || m.Msg == 0x1F) StopTracking();
            }
            base.WndProc(ref m);
        }
    }
}
