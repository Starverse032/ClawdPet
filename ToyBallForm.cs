// Interactive pixel-art bouncy ball desktop toy with physics, Dock avoidance, drag-throw, and pet chasing.
// C# 5 / .NET Framework 4.x.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ClawdPet
{
    class ToyBallForm : Form
    {
        readonly PetContext ctx;
        readonly Surface surf = new Surface();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly List<double[]> dragHist = new List<double[]>();

        double bx, by, vx, vy, spin, lastNow;
        double grabDX, grabDY, dvx, dvy;
        int ps = 3;
        double ui = 1.0;
        Rectangle area, mon;
        bool mouseDown, dragging, hidden, clickThrough, active;
        Point downPos, lastLoc;
        string lastSig;

        public double KickedAt = -999;
        public bool Active { get { return active && !IsDisposed; } }
        public bool IsHeld { get { return dragging || mouseDown; } }
        public double BallX { get { return bx; } }
        public double BallY { get { return by; } }
        public double Radius { get { return 7.0 * ps; } }

        // 14x14 pixel mask for the ball outline and fill.
        static readonly string[] Mask = new string[]
        {
            "....OOOOOO....",
            "..OXXXXXXXXO..",
            ".OXXXXXXXXXXO.",
            ".OXXXXXXXXXXO.",
            "OXXXXXXXXXXXXO",
            "OXXXXXXXXXXXXO",
            "OXXXXXXXXXXXXO",
            "OXXXXXXXXXXXXO",
            "OXXXXXXXXXXXXO",
            "OXXXXXXXXXXXXO",
            ".OXXXXXXXXXXO.",
            ".OXXXXXXXXXXO.",
            "..OXXXXXXXXO..",
            "....OOOOOO...."
        };

        public ToyBallForm(PetContext ctx)
        {
            this.ctx = ctx;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "ClawdBall";
            Bounds = new Rectangle(0, 0, 1, 1);
            menu.Font = PetContext.MenuFont;
            menu.Closed += delegate(object s, ToolStripDropDownClosedEventArgs e)
            {
                ctx.NoteMenuClosed(e.CloseReason == ToolStripDropDownCloseReason.AppFocusChange);
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!ctx.IsExiting && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { surf.Dispose(); menu.Dispose(); }
            base.Dispose(disposing);
        }

        public void DropNear(double x, double y)
        {
            active = true;
            bx = x;
            by = y;
            double side = ctx.Rng.Next(2) == 0 ? -1.0 : 1.0;
            vx = side * (160.0 + ctx.Rng.NextDouble() * 140.0) * ui;
            vy = -260.0 * ui;
            KickedAt = ctx.Now;
            UpdateScreen();
            if (!Visible) Show();
            Native.ShowWindow(Handle, Native.SW_SHOWNA);
            hidden = false;
            lastSig = null;
            Raise();
        }

        public void Dismiss()
        {
            active = false;
            dragging = false;
            mouseDown = false;
            if (IsHandleCreated) Native.ShowWindow(Handle, Native.SW_HIDE);
            hidden = true;
        }

        public void Kick(double nvx, double nvy)
        {
            if (!active) return;
            vx = nvx;
            vy = nvy;
            KickedAt = lastNow;
            SoundFx.PlayBounce(ctx.Settings);
        }

        void Raise()
        {
            if (hidden || !IsHandleCreated) return;
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        void UpdateScreen()
        {
            Point p = new Point((int)Math.Round(bx), (int)Math.Round(by));
            Screen best = null;
            foreach (Screen s in Screen.AllScreens)
                if (s.Bounds.Contains(p)) { best = s; break; }
            if (best == null) best = Screen.FromPoint(p);
            area = best.WorkingArea;
            mon = best.Bounds;
            ui = Dpi.ForPoint(p) / 96.0;
            int nps = Math.Max(1, (int)Math.Floor(ctx.Settings.Size * ui + 0.5));
            if (nps != ps) { ps = nps; lastSig = null; }
        }

        static bool ScreenAt(double x, double y)
        {
            Point p = new Point((int)Math.Round(x), (int)Math.Round(y));
            foreach (Screen s in Screen.AllScreens)
                if (s.WorkingArea.Contains(p)) return true;
            return false;
        }

        double FloorAt(double now)
        {
            ctx.Scanner.Refresh(now);
            double floor = area.Bottom >= mon.Bottom ? area.Bottom - 2 : area.Bottom;
            return ctx.Scanner.DockFloor(mon, bx, Radius, floor, Math.Max(4, 4 * ui));
        }

        Rectangle HitRect()
        {
            int r = (int)Math.Ceiling(Radius) + 2 * ps;
            return new Rectangle((int)Math.Round(bx) - r, (int)Math.Round(by) - r, r * 2, r * 2);
        }

        public void UpdateTick(double dt, double now)
        {
            lastNow = now;
            if (!active || IsDisposed) return;
            UpdateScreen();

            bool wantHide = !dragging && ctx.IsFullscreenAt(new Point((int)Math.Round(bx), (int)Math.Round(by)));
            if (wantHide != hidden)
            {
                hidden = wantHide;
                Native.ShowWindow(Handle, hidden ? Native.SW_HIDE : Native.SW_SHOWNA);
                if (!hidden) Raise();
                lastSig = null;
            }
            if (hidden) return;

            double r = Radius;
            double floor = FloorAt(now);
            bool onGround = false;

            if (dragging)
            {
                if ((Control.MouseButtons & MouseButtons.Left) == 0) EndDrag();
                else
                {
                    Point c = Cursor.Position;
                    double nx = c.X + grabDX;
                    double ny = c.Y + grabDY;
                    dragHist.Add(new double[] { now, nx, ny });
                    while (dragHist.Count > 2 && now - dragHist[0][0] > 0.1) dragHist.RemoveAt(0);
                    double[] o = dragHist[0];
                    double span = now - o[0];
                    if (span > 0.01) { dvx = (nx - o[1]) / span; dvy = (ny - o[2]) / span; }
                    bx = nx;
                    by = ny;
                }
            }
            else
            {
                double gravity = 2400.0 * ui;
                double nvy = Math.Min(vy + gravity * dt, 3800.0 * ui);
                bx += vx * dt;
                by += (vy + nvy) * 0.5 * dt;
                vy = nvy;

                if (bx - r < area.Left && !ScreenAt(bx - r - 2, by))
                {
                    bx = area.Left + r;
                    vx = Math.Abs(vx) * 0.72;
                    if (Math.Abs(vx) > 120 * ui) SoundFx.PlayBounce(ctx.Settings);
                }
                if (bx + r > area.Right && !ScreenAt(bx + r + 2, by))
                {
                    bx = area.Right - r;
                    vx = -Math.Abs(vx) * 0.72;
                    if (Math.Abs(vx) > 120 * ui) SoundFx.PlayBounce(ctx.Settings);
                }
                if (by - r < area.Top && vy < 0 && !ScreenAt(bx, by - r - 2))
                {
                    by = area.Top + r;
                    vy = -vy * 0.65;
                }
                if (by + r >= floor)
                {
                    by = floor - r;
                    if (Math.Abs(vy) > 150.0 * ui)
                    {
                        vy = -vy * 0.70;
                        vx *= 0.90;
                        SoundFx.PlayBounce(ctx.Settings);
                    }
                    else
                    {
                        vy = 0;
                        onGround = true;
                        vx *= Math.Exp(-1.35 * dt);
                        if (Math.Abs(vx) < 8 * ui) vx = 0;
                    }
                }
                spin += (vx * dt) / Math.Max(4.0, r);
            }

            // Ensure ball stays on some screen.
            bool ok = false;
            Point pt = new Point((int)Math.Round(bx), (int)Math.Round(by));
            foreach (Screen s in Screen.AllScreens) if (s.Bounds.Contains(pt)) { ok = true; break; }
            if (!ok) { bx = area.Left + area.Width * 0.5; by = area.Top + area.Height * 0.25; vx = vy = 0; }

            // Click-through when ghost mode or mouse is away.
            Native.POINT np;
            bool cursorOk = Native.GetCursorPos(out np);
            bool wantThrough = ctx.Settings.GhostMode || (!mouseDown && !dragging && cursorOk && !HitRect().Contains(np.X, np.Y));
            if (wantThrough != clickThrough && IsHandleCreated)
            {
                clickThrough = wantThrough;
                int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
                ex = wantThrough ? ex | Native.WS_EX_TRANSPARENT : ex & ~Native.WS_EX_TRANSPARENT;
                Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
            }

            Render(floor, onGround);
        }

        void Render(double floor, bool onGround)
        {
            int ix = (int)Math.Round(bx);
            int iy = (int)Math.Round(by);
            int pad = 3 * ps;
            int half = (int)Math.Ceiling(Radius) + pad;
            int extraBottom = onGround ? 2 * ps : 0;
            Rectangle box = new Rectangle(ix - half, iy - half, half * 2, half * 2 + extraBottom);

            int spinStep = ((int)Math.Round(spin * 2.0)) % 8;
            if (spinStep < 0) spinStep += 8;
            string sig = ps + "|" + spinStep + "|" + (onGround ? 1 : 0) + "|" + ctx.Settings.OpacityPercent;
            if (sig == lastSig)
            {
                if (box.Location != lastLoc)
                {
                    Native.SetWindowPos(Handle, IntPtr.Zero, box.X, box.Y, 0, 0,
                        Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                    lastLoc = box.Location;
                }
                return;
            }

            surf.Ensure(box.Width, box.Height);
            Graphics g = surf.G;
            g.ResetTransform();
            g.Clear(Color.Transparent);
            g.TranslateTransform(-box.X, -box.Y);
            g.SmoothingMode = SmoothingMode.None;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;

            if (onGround)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float sw = 12f * ps;
                float fy = (float)(by + Radius);
                g.SetClip(RectangleF.FromLTRB(ix - sw, fy - 2f * ps, ix + sw, fy));
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(48, 0, 0, 0)))
                    g.FillEllipse(sb, ix - sw / 2f, fy - 1.8f * ps, sw, 3.2f * ps);
                g.ResetClip();
                g.SmoothingMode = SmoothingMode.None;
            }

            float ox = ix - 7f * ps;
            float oy = iy - 7f * ps;
            Color outline = Color.FromArgb(46, 36, 32);
            Color cOrange = Color.FromArgb(228, 118, 84);
            Color cCream = Color.FromArgb(255, 248, 232);
            Color cBlue = Color.FromArgb(92, 162, 236);
            Color cYellow = Color.FromArgb(250, 206, 78);
            Color[] stripes = new Color[] { cOrange, cCream, cBlue, cYellow };

            double angle = spinStep * (Math.PI / 4.0);
            double cosA = Math.Cos(angle);
            double sinA = Math.Sin(angle);

            using (SolidBrush ob = new SolidBrush(outline))
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
            {
                for (int row = 0; row < Mask.Length; row++)
                {
                    string line = Mask[row];
                    for (int col = 0; col < line.Length; col++)
                    {
                        char ch = line[col];
                        if (ch == '.') continue;
                        if (ch == 'O')
                        {
                            g.FillRectangle(ob, ox + col * ps, oy + row * ps, ps, ps);
                        }
                        else
                        {
                            double dx = col - 6.5;
                            double dy = row - 6.5;
                            double rx = dx * cosA - dy * sinA;
                            double ry = dx * sinA + dy * cosA;
                            Color fill;
                            if (Math.Sqrt(rx * rx + ry * ry) < 2.1) fill = cCream;
                            else
                            {
                                double theta = Math.Atan2(ry, rx) + Math.PI;
                                int sector = ((int)(theta / (Math.PI / 2.0))) % 4;
                                fill = stripes[sector];
                            }
                            // Subtle bottom-right shading for pixel depth.
                            if (dx + dy > 4.2)
                                fill = Color.FromArgb(fill.A, Math.Max(0, fill.R - 30), Math.Max(0, fill.G - 30), Math.Max(0, fill.B - 30));
                            using (SolidBrush fb = new SolidBrush(fill))
                                g.FillRectangle(fb, ox + col * ps, oy + row * ps, ps, ps);
                        }
                    }
                }
                // Crisp glossy highlight.
                g.FillRectangle(hb, ox + 4 * ps, oy + 3 * ps, 2 * ps, ps);
                g.FillRectangle(hb, ox + 3 * ps, oy + 4 * ps, ps, 2 * ps);
            }

            g.Flush(FlushIntention.Sync);
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            try
            {
                Native.POINT dst = new Native.POINT(box.X, box.Y);
                Native.POINT src = new Native.POINT(0, 0);
                Native.SIZE size = new Native.SIZE(box.Width, box.Height);
                Native.BLENDFUNCTION bf = new Native.BLENDFUNCTION();
                bf.BlendOp = 0;
                bf.SourceConstantAlpha = (byte)Math.Max(80, Math.Min(255, ctx.Settings.OpacityPercent * 255 / 100));
                bf.AlphaFormat = 1;
                Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, surf.DC, ref src, 0, ref bf, Native.ULW_ALPHA);
            }
            finally { Native.ReleaseDC(IntPtr.Zero, screen); }
            lastSig = sig;
            lastLoc = box.Location;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Point c = Cursor.Position;
            if (e.Button == MouseButtons.Left)
            {
                mouseDown = true;
                downPos = c;
                grabDX = bx - c.X;
                grabDY = by - c.Y;
                Raise();
            }
            else if (e.Button == MouseButtons.Right)
            {
                mouseDown = false;
                ShowMenu(c);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!mouseDown || dragging) return;
            if ((Control.MouseButtons & MouseButtons.Left) == 0) { mouseDown = false; return; }
            Point c = Cursor.Position;
            Size ds = SystemInformation.DragSize;
            if (Math.Abs(c.X - downPos.X) > ds.Width || Math.Abs(c.Y - downPos.Y) > ds.Height)
            {
                dragging = true;
                dragHist.Clear();
                dvx = dvy = 0;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (dragging) EndDrag();
            else if (mouseDown)
            {
                mouseDown = false;
                double side = ctx.Rng.Next(2) == 0 ? -1.0 : 1.0;
                Kick(side * (280.0 + ctx.Rng.NextDouble() * 180.0) * ui, -560.0 * ui);
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
            {
                if (dragging) EndDrag();
                else mouseDown = false;
            }
        }

        void EndDrag()
        {
            if (!dragging) return;
            dragging = false;
            mouseDown = false;
            double lim = 3600.0 * ui;
            vx = Math.Max(-lim, Math.Min(lim, dvx));
            vy = Math.Max(-lim, Math.Min(lim, dvy));
            KickedAt = lastNow;
        }

        void ShowMenu(Point c)
        {
            PetContext.DisposeMenuItems(menu.Items);
            menu.Renderer = ctx.MenuRenderer;
            ToolStripMenuItem kickItem = new ToolStripMenuItem("再踢一脚");
            kickItem.Click += delegate
            {
                double side = ctx.Rng.Next(2) == 0 ? -1.0 : 1.0;
                Kick(side * (360.0 + ctx.Rng.NextDouble() * 200.0) * ui, -680.0 * ui);
            };
            ToolStripMenuItem closeItem = new ToolStripMenuItem("收起小球");
            closeItem.Click += delegate { ctx.Post(Dismiss); };
            menu.Items.Add(kickItem);
            menu.Items.Add(closeItem);
            PetContext.FitMenuFont(menu, c);
            ctx.NoteMenuOpening();
            Native.SetForegroundWindow(Handle);
            menu.Show(c);
        }
    }
}
