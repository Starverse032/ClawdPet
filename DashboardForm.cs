// Modern owner-drawn ClawdPet v2.0 Control Panel Dashboard.
// Supports Live animated preview, Skin/Accessory Workshop, Pomodoro timer, AI Integration Center, and Preferences.
// C# 5 / .NET Framework 4.x.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ClawdPet
{
    class DashboardForm : Form
    {
        readonly PetContext ctx;
        readonly PetSettings settings;
        readonly PetStats stats;
        readonly PomodoroTimer pomo;
        readonly bool offlinePreview;

        readonly System.Windows.Forms.Timer animTimer = new System.Windows.Forms.Timer();
        readonly string[] tabNames = new string[] { "概览与专注", "外观工坊", "AI 联动", "偏好设置" };
        readonly string[] poseNames = new string[] { "站立", "开心", "跳舞", "敲键盘", "喝咖啡" };

        int activeTab;
        int hoverTab = -1;
        int previewPoseIdx;
        bool previewDarkBg;
        double animTime;
        double happyUntil = -1;

        Rectangle[] tabRects = new Rectangle[4];
        Rectangle badgeRect;
        UiPalette pal;

        readonly List<HitArea> hits = new List<HitArea>();
        HitArea hoverHit;

        class HitArea
        {
            public Rectangle Rect;
            public string Id;
            public Action Click;
        }

        public DashboardForm(PetContext ctx) : this(ctx, ctx.Settings, ctx.Stats, ctx.Pomodoro, false) { }

        DashboardForm(PetContext ctx, PetSettings settings, PetStats stats, PomodoroTimer pomo, bool offlinePreview)
        {
            this.ctx = ctx;
            this.settings = settings;
            this.stats = stats;
            this.pomo = pomo;
            this.offlinePreview = offlinePreview;

            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Clawd 控制台 v" + Program.Version;
            try
            {
                using (Bitmap b = IconMaker.Render(32))
                {
                    IntPtr h = b.GetHicon();
                    Icon = (Icon)Icon.FromHandle(h).Clone();
                    Native.DestroyIcon(h);
                }
            }
            catch (Exception) { }

            float scale = GetScale();
            ClientSize = new Size(S(780, scale), S(560, scale));
            ApplyTheme();

            if (!offlinePreview)
            {
                animTimer.Interval = 80;
                animTimer.Tick += delegate
                {
                    animTime += 0.08;
                    Invalidate();
                };
                animTimer.Start();
            }
        }

        float GetScale()
        {
            try
            {
                using (Graphics g = CreateGraphics())
                    return Math.Max(1.0f, Math.Min(2.5f, g.DpiX / 96f));
            }
            catch (Exception) { return 1.0f; }
        }

        static int S(float v, float scale) { return (int)Math.Round(v * scale); }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        public void ApplyTheme()
        {
            pal = ThemeHelper.GetPalette(settings.Theme);
            BackColor = pal.WindowBg;
            ForeColor = pal.Text;
            if (IsHandleCreated)
            {
                try
                {
                    int dark = pal.IsDark ? 1 : 0;
                    DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                }
                catch (Exception) { }
            }
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTheme();
        }

        public void RefreshPreview() { Invalidate(); }
        public void RefreshData() { Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) animTimer.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int ht = -1;
            for (int i = 0; i < tabRects.Length; i++)
                if (tabRects[i].Contains(e.Location)) { ht = i; break; }
            HitArea hh = null;
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].Rect.Contains(e.Location)) { hh = hits[i]; break; }
            if (ht != hoverTab || (hh == null ? null : hh.Id) != (hoverHit == null ? null : hoverHit.Id))
            {
                hoverTab = ht;
                hoverHit = hh;
                Cursor = (ht >= 0 || hh != null) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverTab != -1 || hoverHit != null)
            {
                hoverTab = -1;
                hoverHit = null;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            for (int i = 0; i < tabRects.Length; i++)
            {
                if (tabRects[i].Contains(e.Location))
                {
                    if (activeTab != i) { activeTab = i; Invalidate(); }
                    return;
                }
            }
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                if (hits[i].Rect.Contains(e.Location))
                {
                    if (hits[i].Click != null) hits[i].Click();
                    Invalidate();
                    return;
                }
            }
        }

        void AddHit(Rectangle r, string id, Action onClick)
        {
            hits.Add(new HitArea { Rect = r, Id = id, Click = onClick });
        }

        bool IsHover(string id)
        {
            return hoverHit != null && hoverHit.Id == id;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (pal == null) pal = ThemeHelper.GetPalette(settings.Theme);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(pal.WindowBg);

            hits.Clear();
            float s = ClientSize.Width / 780f;
            int pad = S(20, s);

            DrawHeader(g, s, pad);

            Rectangle content = new Rectangle(pad, S(78, s), ClientSize.Width - pad * 2, ClientSize.Height - S(96, s));
            switch (activeTab)
            {
                case 0: DrawOverviewTab(g, content, s); break;
                case 1: DrawWorkshopTab(g, content, s); break;
                case 2: DrawAiTab(g, content, s); break;
                case 3: DrawSettingsTab(g, content, s); break;
            }
        }

        void DrawHeader(Graphics g, float s, int pad)
        {
            int hh = S(62, s);
            using (SolidBrush br = new SolidBrush(pal.CardBg))
                g.FillRectangle(br, 0, 0, ClientSize.Width, hh);
            using (Pen pen = new Pen(pal.Border, 1f))
                g.DrawLine(pen, 0, hh, ClientSize.Width, hh);

            // Mini Clawd logo
            g.SmoothingMode = SmoothingMode.None;
            Art.DrawSprite(g, pad + S(16, s), S(42, s), Math.Max(1f, (float)Math.Round(1.05f * s)), new Pose(),
                Skins.Get(settings.Skin), settings.Accessory);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Font titleF = Fonts.Text(15.5f * s);
            Font verF = Fonts.Text(10.5f * s);
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("Clawd", titleF, tb, pad + S(38, s), S(16, s));
            using (SolidBrush sb = new SolidBrush(pal.Subtext))
                g.DrawString("v" + Program.Version, verF, sb, pad + S(40, s), S(37, s));

            // Segmented tab bar
            int barX = S(160, s);
            int barW = S(420, s);
            int barH = S(36, s);
            int barY = S(13, s);
            using (GraphicsPath bp = ThemeHelper.RoundedRect(new RectangleF(barX, barY, barW, barH), S(9, s)))
            using (SolidBrush bg = new SolidBrush(pal.CardAltBg))
                g.FillPath(bg, bp);

            int tw = (barW - S(8, s)) / tabNames.Length;
            Font tabF = Fonts.Text(12.5f * s);
            for (int i = 0; i < tabNames.Length; i++)
            {
                Rectangle tr = new Rectangle(barX + S(4, s) + i * tw, barY + S(3, s), tw, barH - S(6, s));
                tabRects[i] = tr;
                bool active = i == activeTab;
                bool hover = i == hoverTab;
                if (active || hover)
                {
                    using (GraphicsPath tp = ThemeHelper.RoundedRect(tr, S(7, s)))
                    using (SolidBrush tbg = new SolidBrush(active ? pal.CardBg : pal.Hover))
                        g.FillPath(tbg, tp);
                    if (active)
                    {
                        using (GraphicsPath tp = ThemeHelper.RoundedRect(tr, S(7, s)))
                        using (Pen tpen = new Pen(pal.Border, 1f))
                            g.DrawPath(tpen, tp);
                    }
                }
                using (SolidBrush tf = new SolidBrush(active ? pal.Accent : pal.Subtext))
                    DrawCenteredText(g, tabNames[i], tabF, tf, tr);
            }

            // Affection level pill badge
            string badge = "Lv." + stats.Level + " · " + stats.Title;
            Font bf = Fonts.Text(11.5f * s);
            int bw = S(148, s);
            badgeRect = new Rectangle(ClientSize.Width - pad - bw, S(16, s), bw, S(30, s));
            using (GraphicsPath bp = ThemeHelper.RoundedRect(badgeRect, S(15, s)))
            using (SolidBrush bb = new SolidBrush(pal.AccentSoft))
                g.FillPath(bb, bp);
            using (SolidBrush bt = new SolidBrush(pal.Accent))
                DrawCenteredText(g, badge, bf, bt, badgeRect);
        }

        // ------------------------------------------------------------------ Tab 0: Overview & Pomodoro
        void DrawOverviewTab(Graphics g, Rectangle area, float s)
        {
            int gap = S(14, s);
            int leftW = S(236, s);
            int rightX = area.X + leftW + gap;
            int rightW = area.Width - leftW - gap;
            int topH = S(374, s);

            // Left card: Live animated Clawd + XP bar
            Rectangle petCard = new Rectangle(area.X, area.Y, leftW, topH);
            DrawCard(g, petCard, s);
            Rectangle clickZone = new Rectangle(petCard.X + S(16, s), petCard.Y + S(16, s), petCard.Width - S(32, s), S(215, s));
            using (GraphicsPath cp = ThemeHelper.RoundedRect(clickZone, S(12, s)))
            using (SolidBrush cb = new SolidBrush(pal.CardAltBg))
                g.FillPath(cb, cp);

            Pose pose = MakePreviewPose(animTime < happyUntil ? 1 : 0);
            g.SmoothingMode = SmoothingMode.None;
            int pps = Math.Max(2, (int)Math.Round(4.0 * s));
            float cx = clickZone.X + clickZone.Width / 2f;
            float cy = clickZone.Bottom - S(36, s);
            Art.DrawSprite(g, cx, cy, pps, pose, Skins.Get(settings.Skin), settings.Accessory);
            if (animTime < happyUntil)
                Art.Glyph(g, Art.HeartPat, cx + 10 * pps, cy - 26 * pps, Math.Max(2, pps / 2), Color.FromArgb(255, 92, 110), Color.FromArgb(92, 26, 38));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            AddHit(clickZone, "pet_preview", delegate
            {
                happyUntil = animTime + 1.4;
                if (!offlinePreview && ctx != null)
                {
                    SoundFx.PlayHappy(settings);
                    PetForm pf = ctx.PrimaryPet;
                    if (pf != null) pf.CmdPet();
                }
            });

            using (SolidBrush hint = new SolidBrush(pal.Subtext))
                DrawCenteredText(g, "点我摸摸头", Fonts.Text(11f * s), hint, new Rectangle(petCard.X, clickZone.Bottom + S(6, s), leftW, S(20, s)));

            // Affection & XP
            int xpY = clickZone.Bottom + S(36, s);
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("亲密度 Lv." + stats.Level, Fonts.Text(14.5f * s), tb, petCard.X + S(18, s), xpY);
            using (SolidBrush sb = new SolidBrush(pal.Accent))
                g.DrawString(stats.Title, Fonts.Text(12.5f * s), sb, petCard.X + S(18, s), xpY + S(24, s));

            Rectangle barRect = new Rectangle(petCard.X + S(18, s), xpY + S(52, s), leftW - S(36, s), S(10, s));
            DrawProgressBar(g, barRect, (float)stats.Progress, pal.Accent);
            using (SolidBrush sb = new SolidBrush(pal.Subtext))
                g.DrawString("经验 " + stats.Xp + " / " + stats.NextLevelXp + " XP", Fonts.Text(11f * s), sb, petCard.X + S(18, s), xpY + S(68, s));

            // Right top: 2x3 stat metric cards
            int cols = 3, rows = 2;
            int smGap = S(10, s);
            int mW = (rightW - smGap * (cols - 1)) / cols;
            int mH = S(78, s);
            string[] mLabels = { "今日陪伴", "累计陪伴", "摸摸头", "喂咖啡", "完成番茄钟", "AI 协作" };
            string[] mValues = {
                PetStats.FormatDuration(stats.TodaySeconds),
                PetStats.FormatDuration(stats.TotalSeconds),
                stats.PetsCount.ToString(),
                stats.CoffeeCount.ToString(),
                stats.PomodorosDone.ToString(),
                stats.AiTasksDone.ToString()
            };
            Color[] mColors = {
                pal.Accent, Color.FromArgb(91, 140, 255), Color.FromArgb(240, 98, 119),
                Color.FromArgb(164, 108, 66), Color.FromArgb(236, 152, 42), Color.FromArgb(16, 163, 127)
            };
            for (int i = 0; i < 6; i++)
            {
                int r = i / cols, c = i % cols;
                Rectangle mr = new Rectangle(rightX + c * (mW + smGap), area.Y + r * (mH + smGap), mW, mH);
                DrawCard(g, mr, s);
                // Top accent dot
                using (SolidBrush db = new SolidBrush(mColors[i]))
                    g.FillEllipse(db, mr.X + S(14, s), mr.Y + S(16, s), S(8, s), S(8, s));
                using (SolidBrush lb = new SolidBrush(pal.Subtext))
                    g.DrawString(mLabels[i], Fonts.Text(11.5f * s), lb, mr.X + S(27, s), mr.Y + S(12, s));
                using (SolidBrush vb = new SolidBrush(pal.Text))
                    g.DrawString(mValues[i], Fonts.Text(20f * s), vb, mr.X + S(14, s), mr.Y + S(36, s));
            }

            // Right bottom: Pomodoro Focus Card
            int pomoY = area.Y + rows * (mH + smGap) + S(4, s);
            Rectangle pomoCard = new Rectangle(rightX, pomoY, rightW, topH - (pomoY - area.Y));
            DrawCard(g, pomoCard, s);

            Color pomoCol = ThemeHelper.BrandColor("pomodoro");
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("番茄钟专注", Fonts.Text(14f * s), tb, pomoCard.X + S(18, s), pomoCard.Y + S(14, s));

            string stateLabel = pomo.State == PomoState.Focus ? "专注中"
                : pomo.State == PomoState.Break ? "短休中"
                : pomo.State == PomoState.Paused ? "已暂停" : "待机中";
            Rectangle stPill = new Rectangle(pomoCard.Right - S(84, s), pomoCard.Y + S(13, s), S(66, s), S(22, s));
            using (GraphicsPath sp = ThemeHelper.RoundedRect(stPill, S(11, s)))
            using (SolidBrush sb = new SolidBrush(pomo.IsActive ? Color.FromArgb(40, pomoCol) : pal.CardAltBg))
                g.FillPath(sb, sp);
            using (SolidBrush st = new SolidBrush(pomo.IsActive ? pomoCol : pal.Subtext))
                DrawCenteredText(g, stateLabel, Fonts.Text(10.5f * s), st, stPill);

            // Big Countdown (Fonts.Text returns a cached Font; never dispose it.)
            Font bigF = Fonts.Text(42f * s);
            using (SolidBrush tb = new SolidBrush(pomo.IsActive ? pomoCol : pal.Text))
                g.DrawString(pomo.FormatRemaining(), bigF, tb, pomoCard.X + S(16, s), pomoCard.Y + S(42, s));

            // Preset pills on the right of countdown
            int[] presets = { 15, 25, 45 };
            int px = pomoCard.Right - S(198, s);
            for (int i = 0; i < presets.Length; i++)
            {
                int m = presets[i];
                Rectangle pr = new Rectangle(px + i * S(62, s), pomoCard.Y + S(56, s), S(54, s), S(30, s));
                bool sel = !pomo.IsActive && pomo.DefaultFocusMinutes == m;
                DrawButton(g, pr, m + "分", "pomo_preset_" + m, sel, false, s);
                AddHit(pr, "pomo_preset_" + m, delegate
                {
                    if (!offlinePreview && ctx != null) ctx.StartPomodoroFocus(m);
                    else pomo.StartFocus(m);
                });
            }

            Rectangle pBar = new Rectangle(pomoCard.X + S(18, s), pomoCard.Y + S(104, s), pomoCard.Width - S(36, s), S(8, s));
            DrawProgressBar(g, pBar, (float)pomo.Progress, pomoCol);

            // Action buttons row
            int by = pomoCard.Y + S(124, s);
            int bw = (pomoCard.Width - S(36, s) - S(24, s)) / 4;
            Rectangle b1 = new Rectangle(pomoCard.X + S(18, s), by, bw, S(36, s));
            Rectangle b2 = new Rectangle(b1.Right + S(8, s), by, bw, S(36, s));
            Rectangle b3 = new Rectangle(b2.Right + S(8, s), by, bw, S(36, s));
            Rectangle b4 = new Rectangle(b3.Right + S(8, s), by, bw, S(36, s));

            DrawButton(g, b1, pomo.IsActive ? "重新开始" : "开始专注", "pomo_start", false, true, s);
            AddHit(b1, "pomo_start", delegate
            {
                if (!offlinePreview && ctx != null) ctx.StartPomodoroFocus(settings.PomodoroFocusMin);
            });
            DrawButton(g, b2, pomo.State == PomoState.Paused ? "继续计时" : "暂停", "pomo_pause", false, false, s);
            AddHit(b2, "pomo_pause", delegate
            {
                if (!offlinePreview && ctx != null) ctx.TogglePomodoroPause();
            });
            DrawButton(g, b3, "短休 5 分", "pomo_break", false, false, s);
            AddHit(b3, "pomo_break", delegate
            {
                if (!offlinePreview && ctx != null) ctx.StartPomodoroBreak(5);
            });
            DrawButton(g, b4, "重置", "pomo_reset", false, false, s);
            AddHit(b4, "pomo_reset", delegate
            {
                if (!offlinePreview && ctx != null) ctx.ResetPomodoro();
            });

            // Bottom quick interaction strip
            Rectangle strip = new Rectangle(area.X, area.Y + topH + gap, area.Width, S(70, s));
            DrawCard(g, strip, s);
            bool ballOn = ctx != null && ctx.Ball != null && ctx.Ball.Active;
            string[] qLabels = { "摸摸头", "喂咖啡", ballOn ? "收起小球" : "扔小球", "跳个舞", "召唤伙伴", "全部叫回" };
            int qGap = S(10, s);
            int qW = (strip.Width - S(32, s) - qGap * (qLabels.Length - 1)) / qLabels.Length;
            for (int i = 0; i < qLabels.Length; i++)
            {
                int idx = i;
                Rectangle qr = new Rectangle(strip.X + S(16, s) + i * (qW + qGap), strip.Y + S(16, s), qW, S(38, s));
                DrawButton(g, qr, qLabels[i], "quick_" + i, i == 2 && ballOn, false, s);
                AddHit(qr, "quick_" + i, delegate
                {
                    if (offlinePreview || ctx == null) return;
                    PetForm pf = ctx.PrimaryPet;
                    if (idx == 0 && pf != null) pf.CmdPet();
                    else if (idx == 1 && pf != null) pf.CmdCoffee();
                    else if (idx == 2) ctx.ToggleBall();
                    else if (idx == 3 && pf != null) pf.CmdDance();
                    else if (idx == 4) ctx.Spawn(false);
                    else if (idx == 5) ctx.RecallAll();
                });
            }
        }

        // ------------------------------------------------------------------ Tab 1: Appearance Workshop
        void DrawWorkshopTab(Graphics g, Rectangle area, float s)
        {
            int gap = S(14, s);
            int leftW = S(256, s);
            int rightX = area.X + leftW + gap;
            int rightW = area.Width - leftW - gap;

            // Left large preview card
            Rectangle pvCard = new Rectangle(area.X, area.Y, leftW, area.Height);
            DrawCard(g, pvCard, s);

            Rectangle stage = new Rectangle(pvCard.X + S(16, s), pvCard.Y + S(16, s), leftW - S(32, s), S(300, s));
            using (GraphicsPath sp = ThemeHelper.RoundedRect(stage, S(12, s)))
            using (SolidBrush sb = new SolidBrush(previewDarkBg ? Color.FromArgb(30, 30, 36) : Color.FromArgb(245, 240, 232)))
                g.FillPath(sb, sp);

            SkinPalette curSkin = Skins.Get(settings.Skin);
            Pose pvPose = MakePreviewPose(previewPoseIdx);
            g.SmoothingMode = SmoothingMode.None;
            int pps = Math.Max(3, (int)Math.Round(4.6f * s));
            float px = stage.X + stage.Width / 2f - (pvPose.Frame >= 0 ? 10 * pps : 0);
            float py = stage.Bottom - S(52, s);
            Art.DrawSprite(g, px, py, pps, pvPose, curSkin, settings.Accessory);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (SolidBrush lb = new SolidBrush(previewDarkBg ? Color.FromArgb(215, 210, 205) : pal.Subtext))
                DrawCenteredText(g, curSkin.Name + " · " + Accessories.Name(settings.Accessory) + " · " + poseNames[previewPoseIdx],
                    Fonts.Text(11.5f * s), lb, new Rectangle(stage.X, stage.Bottom - S(30, s), stage.Width, S(24, s)));

            // Stage toggle buttons
            int btY = stage.Bottom + S(14, s);
            int btW = (stage.Width - S(8, s)) / 2;
            Rectangle bgBtn = new Rectangle(stage.X, btY, btW, S(34, s));
            Rectangle poseBtn = new Rectangle(bgBtn.Right + S(8, s), btY, btW, S(34, s));
            DrawButton(g, bgBtn, previewDarkBg ? "切换浅底" : "切换深底", "pv_bg", false, false, s);
            AddHit(bgBtn, "pv_bg", delegate { previewDarkBg = !previewDarkBg; });
            DrawButton(g, poseBtn, "切换姿势", "pv_pose", false, false, s);
            AddHit(poseBtn, "pv_pose", delegate { previewPoseIdx = (previewPoseIdx + 1) % poseNames.Length; });

            // Tips card info
            Rectangle tipBox = new Rectangle(stage.X, btY + S(48, s), stage.Width, S(54, s));
            using (GraphicsPath tp = ThemeHelper.RoundedRect(tipBox, S(10, s)))
            using (SolidBrush tb = new SolidBrush(pal.AccentSoft))
                g.FillPath(tb, tp);
            using (SolidBrush tt = new SolidBrush(pal.SelectedText))
                DrawCenteredText(g, "所有外观调整即时生效\n并自动保存至本地配置", Fonts.Text(11f * s), tt, tipBox);

            // Right workshop card
            Rectangle wCard = new Rectangle(rightX, area.Y, rightW, area.Height);
            DrawCard(g, wCard, s);
            int rx = wCard.X + S(20, s);
            int rw = wCard.Width - S(40, s);
            int ry = wCard.Y + S(14, s);

            // Skins section
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("皮肤配色", Fonts.Text(13f * s), tb, rx, ry);
            ry += S(24, s);
            int skCols = 4;
            int skGap = S(8, s);
            int skW = (rw - skGap * (skCols - 1)) / skCols;
            int skH = S(36, s);
            for (int i = 0; i < Skins.All.Length; i++)
            {
                SkinPalette sp = Skins.All[i];
                int r = i / skCols, c = i % skCols;
                Rectangle sr = new Rectangle(rx + c * (skW + skGap), ry + r * (skH + skGap), skW, skH);
                bool sel = settings.Skin == sp.Id;
                bool hov = IsHover("skin_" + i);
                using (GraphicsPath path = ThemeHelper.RoundedRect(sr, S(8, s)))
                {
                    using (SolidBrush bg = new SolidBrush(sel ? pal.SelectedBg : (hov ? pal.Hover : pal.CardAltBg)))
                        g.FillPath(bg, path);
                    using (Pen pen = new Pen(sel ? pal.Accent : pal.Border, sel ? 1.8f : 1f))
                        g.DrawPath(pen, path);
                }
                int dot = S(16, s);
                Rectangle dr = new Rectangle(sr.X + S(10, s), sr.Y + (sr.Height - dot) / 2, dot, dot);
                using (SolidBrush db = new SolidBrush(sp.Body)) g.FillEllipse(db, dr);
                using (Pen dp = new Pen(Color.FromArgb(60, 0, 0, 0), 1f)) g.DrawEllipse(dp, dr);
                using (SolidBrush lt = new SolidBrush(sel ? pal.SelectedText : pal.Text))
                    g.DrawString(sp.Name, Fonts.Text(11.5f * s), lt, dr.Right + S(7, s), sr.Y + S(10, s));
                PetSkin id = sp.Id;
                AddHit(sr, "skin_" + i, delegate
                {
                    settings.Skin = id;
                    settings.Save();
                    if (!offlinePreview && ctx != null) ctx.NotifyAppearanceChanged();
                });
            }
            ry += 2 * (skH + skGap) + S(10, s);

            // Accessories section
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("像素配饰", Fonts.Text(13f * s), tb, rx, ry);
            ry += S(24, s);
            int acCols = 4, acGap = S(8, s);
            int acW = (rw - acGap * (acCols - 1)) / acCols;
            int acH = S(32, s);
            for (int i = 0; i < Accessories.Names.Length; i++)
            {
                PetAccessory acc = (PetAccessory)i;
                int r = i / acCols, c = i % acCols;
                Rectangle ar = new Rectangle(rx + c * (acW + acGap), ry + r * (acH + acGap), acW, acH);
                DrawButton(g, ar, Accessories.Names[i], "acc_" + i, settings.Accessory == acc, false, s);
                AddHit(ar, "acc_" + i, delegate
                {
                    settings.Accessory = acc;
                    settings.Save();
                    if (!offlinePreview && ctx != null) ctx.NotifyAppearanceChanged();
                });
            }
            ry += 2 * (acH + acGap) + S(12, s);

            // Theme row
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("界面与气泡主题", Fonts.Text(13f * s), tb, rx, ry);
            ry += S(24, s);
            int thGap = S(8, s);
            int thW = (rw - thGap * 2) / 3;
            for (int i = 0; i < 3; i++)
            {
                UiThemeMode mode = (UiThemeMode)i;
                Rectangle tr = new Rectangle(rx + i * (thW + thGap), ry, thW, S(32, s));
                DrawButton(g, tr, ThemeHelper.ThemeName(mode), "theme_" + i, settings.Theme == mode, false, s);
                AddHit(tr, "theme_" + i, delegate
                {
                    settings.Theme = mode;
                    settings.Save();
                    if (!offlinePreview && ctx != null) ctx.RefreshTheme();
                    else ApplyTheme();
                });
            }
            ry += S(44, s);

            // Size row
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("桌宠大小", Fonts.Text(13f * s), tb, rx, ry);
            ry += S(24, s);
            int[] sizes = { 2, 3, 4, 6 };
            string[] szNames = { "小", "中", "大", "特大" };
            int szW = (rw - S(8, s) * 3) / 4;
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                Rectangle sr = new Rectangle(rx + i * (szW + S(8, s)), ry, szW, S(32, s));
                DrawButton(g, sr, szNames[i], "sz_" + sz, settings.Size == sz, false, s);
                AddHit(sr, "sz_" + sz, delegate
                {
                    settings.Size = sz;
                    settings.Save();
                    if (!offlinePreview && ctx != null) ctx.NotifyAppearanceChanged();
                });
            }
            ry += S(44, s);

            // Opacity row
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("透明度", Fonts.Text(13f * s), tb, rx, ry);
            ry += S(24, s);
            int[] opacs = { 100, 85, 70, 50 };
            for (int i = 0; i < opacs.Length; i++)
            {
                int op = opacs[i];
                Rectangle or = new Rectangle(rx + i * (szW + S(8, s)), ry, szW, S(32, s));
                DrawButton(g, or, op + "%", "op_" + op, settings.OpacityPercent == op, false, s);
                AddHit(or, "op_" + op, delegate
                {
                    settings.OpacityPercent = op;
                    settings.Save();
                    if (!offlinePreview && ctx != null) ctx.NotifyAppearanceChanged();
                });
            }
        }

        // ------------------------------------------------------------------ Tab 2: AI Integration Center
        void DrawAiTab(Graphics g, Rectangle area, float s)
        {
            int gap = S(14, s);

            // Top status banner
            Rectangle banner = new Rectangle(area.X, area.Y, area.Width, S(78, s));
            DrawCard(g, banner, s);
            Color dotCol = settings.ClaudeEnabled ? pal.Success : pal.Subtext;
            using (SolidBrush db = new SolidBrush(dotCol))
                g.FillEllipse(db, banner.X + S(20, s), banner.Y + S(24, s), S(12, s), S(12, s));
            string curText = !settings.ClaudeEnabled ? "AI 联动已暂停"
                : ctx != null ? ctx.Claude.StatusText : "Clawd · 等待 AI 联动";
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString(curText, Fonts.Text(15f * s), tb, banner.X + S(40, s), banner.Y + S(17, s));
            int sessCount = ctx != null ? ctx.Claude.SessionCount : 0;
            using (SolidBrush sb = new SolidBrush(pal.Subtext))
                g.DrawString("当前活跃会话：" + sessCount + " 个 · 仅读取状态元数据，绝不保存提示词与对话内容",
                    Fonts.Text(11.5f * s), sb, banner.X + S(40, s), banner.Y + S(44, s));

            Rectangle toggleBtn = new Rectangle(banner.Right - S(126, s), banner.Y + S(22, s), S(106, s), S(34, s));
            DrawButton(g, toggleBtn, settings.ClaudeEnabled ? "暂停联动" : "启用联动", "ai_toggle", settings.ClaudeEnabled, false, s);
            AddHit(toggleBtn, "ai_toggle", delegate
            {
                settings.ClaudeEnabled = !settings.ClaudeEnabled;
                settings.Save();
            });

            // 2x2 integration cards
            int gy = banner.Bottom + gap;
            int cw = (area.Width - gap) / 2;
            int ch = S(132, s);
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            bool agOk = FileHasClawd(Path.Combine(user, @".gemini\config\hooks.json"))
                     || FileHasClawd(Path.Combine(user, @".gemini\config\mcp_config.json"));
            bool ccOk = FileHasClawd(Path.Combine(user, @".claude\settings.json"));
            bool cdOk = FileHasClawd(Path.Combine(appData, @"Claude\claude_desktop_config.json"));
            bool cxOk = FileHasClawd(Path.Combine(user, @".codex\hooks.json"))
                     || FileHasClawd(Path.Combine(user, @".codex\config.toml"));

            string[] titles = { "Antigravity Desktop", "Claude Code", "Claude Desktop", "Codex / ChatGPT" };
            string[] brands = { "antigravity", "claude", "claude", "chatgpt" };
            bool[] states = { agOk, ccOk, cdOk, cxOk };
            string[] descs = {
                "原生生命周期 Hooks + 本地 MCP 工具\n实时显示思考、工具调用、等待与完成礼花",
                "终端 / VS Code / Desktop Code 页\n支持 10 个状态 Hooks 与并发会话优先级",
                "普通 Chat 页本地 MCP 控制器\n可在对话中主动控制桌宠动作与气泡",
                "Codex 生命周期 Hooks + MCP 工具\n内置后台 rollout 补偿，防止漏发 Stop"
            };
            string[] scripts = { "Connect-Antigravity.ps1", "Connect-ClaudeCode.ps1", "Connect-ClaudeDesktop.ps1", "Connect-CodexHooks.ps1" };

            for (int i = 0; i < 4; i++)
            {
                int r = i / 2, c = i % 2;
                Rectangle cr = new Rectangle(area.X + c * (cw + gap), gy + r * (ch + gap), cw, ch);
                DrawCard(g, cr, s);

                Color bc = ThemeHelper.BrandColor(brands[i]);
                using (GraphicsPath bp = ThemeHelper.RoundedRect(new RectangleF(cr.X, cr.Y + S(18, s), S(4, s), S(32, s)), 2f))
                using (SolidBrush bb = new SolidBrush(bc))
                    g.FillPath(bb, bp);

                using (SolidBrush tb = new SolidBrush(pal.Text))
                    g.DrawString(titles[i], Fonts.Text(14.5f * s), tb, cr.X + S(18, s), cr.Y + S(16, s));

                Rectangle pill = new Rectangle(cr.Right - S(84, s), cr.Y + S(16, s), S(68, s), S(24, s));
                Color stCol = states[i] ? pal.Success : pal.Subtext;
                using (GraphicsPath pp = ThemeHelper.RoundedRect(pill, S(12, s)))
                using (SolidBrush pb = new SolidBrush(Color.FromArgb(states[i] ? 38 : 26, stCol)))
                    g.FillPath(pb, pp);
                using (SolidBrush pt = new SolidBrush(stCol))
                    DrawCenteredText(g, states[i] ? "已连接" : "未配置", Fonts.Text(11f * s), pt, pill);

                using (SolidBrush db = new SolidBrush(pal.Subtext))
                    g.DrawString(descs[i], Fonts.Text(11.5f * s), db, cr.X + S(18, s), cr.Y + S(50, s));
                using (SolidBrush sb = new SolidBrush(bc))
                    g.DrawString("接入脚本：" + scripts[i], Fonts.Text(11f * s), sb, cr.X + S(18, s), cr.Bottom - S(28, s));
            }

            // Bottom live demo strip
            Rectangle demo = new Rectangle(area.X, gy + 2 * (ch + gap), area.Width, S(76, s));
            DrawCard(g, demo, s);
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("联动效果即时预览", Fonts.Text(13.5f * s), tb, demo.X + S(20, s), demo.Y + S(16, s));
            using (SolidBrush sb = new SolidBrush(pal.Subtext))
                g.DrawString("无需等待 AI 回复，点一下立刻看动画与音效", Fonts.Text(11f * s), sb, demo.X + S(20, s), demo.Y + S(42, s));

            string[] dLabels = { "模拟思考中", "模拟等待确认", "模拟回复完成" };
            string[] dKinds = { "thinking", "waiting", "done" };
            int dx = demo.Right - S(366, s);
            for (int i = 0; i < 3; i++)
            {
                string kind = dKinds[i];
                Rectangle dr = new Rectangle(dx + i * S(118, s), demo.Y + S(21, s), S(108, s), S(34, s));
                DrawButton(g, dr, dLabels[i], "demo_" + kind, false, i == 2, s);
                AddHit(dr, "demo_" + kind, delegate
                {
                    if (!offlinePreview && ctx != null) ctx.SimulateAi(kind);
                });
            }
        }

        // ------------------------------------------------------------------ Tab 3: Preferences
        void DrawSettingsTab(Graphics g, Rectangle area, float s)
        {
            int gap = S(14, s);
            int colW = (area.Width - gap) / 2;

            // Card A: Behavior
            Rectangle c1 = new Rectangle(area.X, area.Y, colW, S(246, s));
            DrawCard(g, c1, s);
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("互动与行为", Fonts.Text(14.5f * s), tb, c1.X + S(20, s), c1.Y + S(16, s));
            int y1 = c1.Y + S(52, s);
            y1 = DrawToggleRow(g, c1.X + S(20, s), y1, colW - S(40, s), "跟随鼠标", "桌宠会追着你的光标跑", settings.Follow, "pref_follow", s, delegate
            { settings.Follow = !settings.Follow; settings.Save(); });
            y1 = DrawToggleRow(g, c1.X + S(20, s), y1, colW - S(40, s), "在窗口上行走", "关掉后只在任务栏/Dock 上散步", settings.WalkOnWindows, "pref_walk", s, delegate
            { settings.WalkOnWindows = !settings.WalkOnWindows; settings.Save(); });
            y1 = DrawToggleRow(g, c1.X + S(20, s), y1, colW - S(40, s), "多宠随机换装", "召唤的小伙伴自动搭配皮肤配饰", settings.RandomBuddyLook, "pref_buddy", s, delegate
            { settings.RandomBuddyLook = !settings.RandomBuddyLook; settings.Save(); });
            DrawToggleRow(g, c1.X + S(20, s), y1, colW - S(40, s), "鼠标穿透（勿扰）", "完全不挡点击，从托盘图标恢复", settings.GhostMode, "pref_ghost", s, delegate
            { settings.GhostMode = !settings.GhostMode; settings.Save(); });

            // Card B: Alerts & Sound
            Rectangle c2 = new Rectangle(area.X + colW + gap, area.Y, colW, S(246, s));
            DrawCard(g, c2, s);
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("提示与音效", Fonts.Text(14.5f * s), tb, c2.X + S(20, s), c2.Y + S(16, s));
            int y2 = c2.Y + S(52, s);
            y2 = DrawToggleRow(g, c2.X + S(20, s), y2, colW - S(40, s), "安静模式", "关闭主动碎碎念与气泡打扰", settings.Quiet, "pref_quiet", s, delegate
            {
                settings.Quiet = !settings.Quiet;
                settings.Save();
                if (settings.Quiet && ctx != null) foreach (PetForm pf in ctx.Pets) pf.ClearBubble();
            });
            y2 = DrawToggleRow(g, c2.X + S(20, s), y2, colW - S(40, s), "8-bit 合成音效", "点击、喝咖啡、AI 完成时轻声提示", settings.SoundEnabled, "pref_sound", s, delegate
            { settings.SoundEnabled = !settings.SoundEnabled; settings.Save(); });
            y2 = DrawToggleRow(g, c2.X + S(20, s), y2, colW - S(40, s), "全屏自动隐藏", "看视频、玩游戏或演示时自动避让", settings.HideFullscreen, "pref_full", s, delegate
            { settings.HideFullscreen = !settings.HideFullscreen; settings.Save(); });
            DrawToggleRow(g, c2.X + S(20, s), y2, colW - S(40, s), "定时休息提醒", "连续用电脑达到设定时长后挥手提醒", settings.Reminders, "pref_remind", s, delegate
            { settings.Reminders = !settings.Reminders; settings.Save(); });

            // Card C: Reminder interval & Audio test
            Rectangle c3 = new Rectangle(area.X, c1.Bottom + gap, area.Width, S(96, s));
            DrawCard(g, c3, s);
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("休息提醒间隔", Fonts.Text(13.5f * s), tb, c3.X + S(20, s), c3.Y + S(18, s));
            int[] mins = { 20, 30, 45, 60 };
            int mx = c3.X + S(20, s);
            for (int i = 0; i < mins.Length; i++)
            {
                int mv = mins[i];
                Rectangle mr = new Rectangle(mx + i * S(76, s), c3.Y + S(46, s), S(68, s), S(32, s));
                DrawButton(g, mr, mv + " 分", "rem_" + mv, settings.RemindMinutes == mv, false, s);
                AddHit(mr, "rem_" + mv, delegate
                {
                    settings.RemindMinutes = mv;
                    settings.Save();
                });
            }

            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("音效试听", Fonts.Text(13.5f * s), tb, c3.Right - S(216, s), c3.Y + S(18, s));
            Rectangle sTest1 = new Rectangle(c3.Right - S(216, s), c3.Y + S(46, s), S(92, s), S(32, s));
            Rectangle sTest2 = new Rectangle(c3.Right - S(116, s), c3.Y + S(46, s), S(96, s), S(32, s));
            DrawButton(g, sTest1, "开心音效", "snd_happy", false, false, s);
            AddHit(sTest1, "snd_happy", delegate { SoundFx.Play(SoundKind.Happy, settings, true); });
            DrawButton(g, sTest2, "完成和弦", "snd_done", false, false, s);
            AddHit(sTest2, "snd_done", delegate { SoundFx.Play(SoundKind.Success, settings, true); });

            // Card D: System & Data
            Rectangle c4 = new Rectangle(area.X, c3.Bottom + gap, area.Width, S(94, s));
            DrawCard(g, c4, s);
            bool autoOn = !offlinePreview && AutoStart.Enabled;
            Rectangle autoBtn = new Rectangle(c4.X + S(20, s), c4.Y + S(28, s), S(160, s), S(38, s));
            DrawButton(g, autoBtn, autoOn ? "开机自启：已开启" : "开机自启：未开启", "sys_auto", autoOn, false, s);
            AddHit(autoBtn, "sys_auto", delegate { if (!offlinePreview) AutoStart.Enabled = !AutoStart.Enabled; });

            Rectangle dirBtn = new Rectangle(autoBtn.Right + S(12, s), c4.Y + S(28, s), S(148, s), S(38, s));
            DrawButton(g, dirBtn, "打开数据目录", "sys_dir", false, false, s);
            AddHit(dirBtn, "sys_dir", delegate
            {
                try
                {
                    Directory.CreateDirectory(PetSettings.Dir);
                    Process.Start("explorer.exe", PetSettings.Dir);
                }
                catch (Exception) { }
            });

            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString("ClawdPet v" + Program.Version, Fonts.Text(13.5f * s), tb, c4.Right - S(230, s), c4.Y + S(26, s));
            using (SolidBrush sb = new SolidBrush(pal.Subtext))
                g.DrawString("零外部依赖 · .NET Framework 4.x", Fonts.Text(11f * s), sb, c4.Right - S(230, s), c4.Y + S(50, s));
        }

        // ------------------------------------------------------------------ Helpers
        int DrawToggleRow(Graphics g, int x, int y, int w, string title, string sub, bool value, string id, float s, Action toggle)
        {
            using (SolidBrush tb = new SolidBrush(pal.Text))
                g.DrawString(title, Fonts.Text(12.5f * s), tb, x, y);
            using (SolidBrush sb = new SolidBrush(pal.Subtext))
                g.DrawString(sub, Fonts.Text(10.5f * s), sb, x, y + S(19, s));

            int sw = S(40, s), sh = S(22, s);
            Rectangle tr = new Rectangle(x + w - sw, y + S(6, s), sw, sh);
            using (GraphicsPath tp = ThemeHelper.RoundedRect(tr, sh / 2f))
            using (SolidBrush bg = new SolidBrush(value ? pal.Accent : pal.TrackBg))
                g.FillPath(bg, tp);
            int kd = sh - S(6, s);
            int kx = value ? tr.Right - kd - S(3, s) : tr.X + S(3, s);
            using (SolidBrush kb = new SolidBrush(Color.White))
                g.FillEllipse(kb, kx, tr.Y + S(3, s), kd, kd);

            AddHit(new Rectangle(x, y, w, S(40, s)), id, toggle);
            return y + S(46, s);
        }

        void DrawCard(Graphics g, Rectangle r, float s)
        {
            using (GraphicsPath path = ThemeHelper.RoundedRect(r, S(14, s)))
            {
                using (SolidBrush br = new SolidBrush(pal.CardBg)) g.FillPath(br, path);
                using (Pen pen = new Pen(pal.Border, 1f)) g.DrawPath(pen, path);
            }
        }

        void DrawButton(Graphics g, Rectangle r, string text, string id, bool selected, bool primary, float s)
        {
            bool hov = IsHover(id);
            Color bg, fg, bd;
            if (primary)
            {
                bg = hov ? pal.AccentHover : pal.Accent;
                fg = Color.White;
                bd = bg;
            }
            else if (selected)
            {
                bg = pal.SelectedBg;
                fg = pal.SelectedText;
                bd = pal.Accent;
            }
            else
            {
                bg = hov ? pal.Hover : pal.CardAltBg;
                fg = pal.Text;
                bd = pal.Border;
            }
            using (GraphicsPath path = ThemeHelper.RoundedRect(r, S(8, s)))
            {
                using (SolidBrush br = new SolidBrush(bg)) g.FillPath(br, path);
                using (Pen pen = new Pen(bd, selected ? 1.5f : 1f)) g.DrawPath(pen, path);
            }
            using (SolidBrush tb = new SolidBrush(fg))
                DrawCenteredText(g, text, Fonts.Text(11.5f * s), tb, r);
        }

        void DrawProgressBar(Graphics g, Rectangle r, float progress, Color fill)
        {
            float p = Math.Max(0f, Math.Min(1f, progress));
            using (GraphicsPath tp = ThemeHelper.RoundedRect(r, r.Height / 2f))
            using (SolidBrush tb = new SolidBrush(pal.TrackBg))
                g.FillPath(tb, tp);
            if (p > 0.01f)
            {
                int fw = Math.Max(r.Height, (int)Math.Round(r.Width * p));
                using (GraphicsPath fp = ThemeHelper.RoundedRect(new RectangleF(r.X, r.Y, fw, r.Height), r.Height / 2f))
                using (SolidBrush fb = new SolidBrush(fill))
                    g.FillPath(fb, fp);
            }
        }

        static void DrawCenteredText(Graphics g, string text, Font f, Brush b, Rectangle r)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, f, b, r, sf);
            }
        }

        Pose MakePreviewPose(int idx)
        {
            Pose p = new Pose();
            bool blink = !offlinePreview && (animTime % 3.6) > 3.45;
            switch (idx)
            {
                case 1:
                    p.Eyes = EyeStyle.Happy; p.Blush = true; p.ArmL = p.ArmR = ArmStyle.Up;
                    break;
                case 2:
                    int beat = (int)(animTime / 0.32);
                    p.ArmL = beat % 2 == 0 ? ArmStyle.Up : ArmStyle.Normal;
                    p.ArmR = beat % 2 == 0 ? ArmStyle.Normal : ArmStyle.Up;
                    p.Eyes = EyeStyle.Happy;
                    if (beat % 2 == 1) { p.LegLen = 3; p.BodyW = 26; p.BodyH = 15; }
                    break;
                case 3:
                    p.Frame = Typing.Loop[(int)(animTime * 6) % Typing.Loop.Length];
                    break;
                case 4:
                    p.HoldingCoffee = true; p.ArmR = ArmStyle.Out; p.Eyes = EyeStyle.Happy; p.Blush = true;
                    break;
                default:
                    if (Math.Sin(animTime * 2.2) > 0.55) p.BodyH = 15;
                    if (blink) p.Eyes = EyeStyle.Closed;
                    break;
            }
            return p;
        }

        static bool FileHasClawd(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                string txt = File.ReadAllText(path, Encoding.UTF8);
                return txt.IndexOf("clawdpet", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (Exception) { return false; }
        }

        // Offline screenshot generator for visual inspection without touching user settings or desktop.
        public static void DumpPreviewTabs(string dir)
        {
            Directory.CreateDirectory(dir);
            PetSettings sLight = new PetSettings
            {
                Theme = UiThemeMode.Light, Skin = PetSkin.Classic, Accessory = PetAccessory.Headphones,
                SoundEnabled = true, Reminders = true, RemindMinutes = 45
            };
            PetStats st = new PetStats
            {
                TotalSeconds = 18600, TodaySeconds = 5400, PetsCount = 24,
                CoffeeCount = 6, PomodorosDone = 5, AiTasksDone = 19, Xp = 215
            };
            PomodoroTimer pm = new PomodoroTimer();
            pm.StartFocus(25);
            pm.Tick(378); // 18:42 remaining

            using (DashboardForm f = new DashboardForm(null, sLight, st, pm, true))
            {
                f.CreateControl();
                for (int tab = 0; tab < 4; tab++)
                {
                    f.activeTab = tab;
                    if (tab == 1) { f.previewPoseIdx = 4; }
                    using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                        bmp.Save(Path.Combine(dir, "tab" + tab + "_light.png"), ImageFormat.Png);
                    }
                }
            }

            PetSettings sDark = new PetSettings
            {
                Theme = UiThemeMode.Dark, Skin = PetSkin.Obsidian, Accessory = PetAccessory.Crown,
                SoundEnabled = true, Reminders = true, RemindMinutes = 30
            };
            using (DashboardForm f = new DashboardForm(null, sDark, st, pm, true))
            {
                f.CreateControl();
                for (int tab = 0; tab < 4; tab++)
                {
                    f.activeTab = tab;
                    if (tab == 1) { f.previewDarkBg = true; f.previewPoseIdx = 3; }
                    using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                        bmp.Save(Path.Combine(dir, "tab" + tab + "_dark.png"), ImageFormat.Png);
                    }
                }
            }
        }
    }
}
