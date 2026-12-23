// Skins, accessories, light/dark UI palettes, AI brand accents, and modern Win11-style menu renderer.
// C# 5 / .NET Framework 4.x.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ClawdPet
{
    enum PetSkin
    {
        Classic = 0,
        Sakura = 1,
        Mint = 2,
        Ocean = 3,
        Lavender = 4,
        Obsidian = 5,
        Gold = 6
    }

    enum PetAccessory
    {
        None = 0,
        Headphones = 1,
        Sunglasses = 2,
        Crown = 3,
        SantaHat = 4,
        Ribbon = 5,
        Beret = 6,
        Sprout = 7
    }

    enum UiThemeMode
    {
        Auto = 0,
        Light = 1,
        Dark = 2
    }

    class SkinPalette
    {
        public PetSkin Id;
        public string Name;
        public string ShortName;
        public Color Body;
        public Color Shade;
        public Color Eye;
        public Color Blush;
        public Color Laptop;
        public Color Accent;
    }

    static class Skins
    {
        public static readonly SkinPalette[] All = new SkinPalette[]
        {
            new SkinPalette
            {
                Id = PetSkin.Classic,
                Name = "经典橙",
                ShortName = "经典",
                Body = Color.FromArgb(215, 119, 87),     // #D77757
                Shade = Color.FromArgb(190, 104, 77),    // #BE684D
                Eye = Color.FromArgb(28, 20, 18),        // #1C1412
                Blush = Color.FromArgb(245, 158, 150),   // #F59E96
                Laptop = Color.FromArgb(139, 139, 139),
                Accent = Color.FromArgb(215, 119, 87)
            },
            new SkinPalette
            {
                Id = PetSkin.Sakura,
                Name = "樱花粉",
                ShortName = "樱花",
                Body = Color.FromArgb(242, 158, 178),
                Shade = Color.FromArgb(214, 126, 150),
                Eye = Color.FromArgb(58, 28, 38),
                Blush = Color.FromArgb(255, 116, 146),
                Laptop = Color.FromArgb(166, 150, 162),
                Accent = Color.FromArgb(236, 124, 154)
            },
            new SkinPalette
            {
                Id = PetSkin.Mint,
                Name = "薄荷绿",
                ShortName = "薄荷",
                Body = Color.FromArgb(110, 198, 166),
                Shade = Color.FromArgb(82, 166, 136),
                Eye = Color.FromArgb(22, 42, 36),
                Blush = Color.FromArgb(244, 160, 162),
                Laptop = Color.FromArgb(128, 146, 140),
                Accent = Color.FromArgb(74, 178, 142)
            },
            new SkinPalette
            {
                Id = PetSkin.Ocean,
                Name = "海盐蓝",
                ShortName = "海盐",
                Body = Color.FromArgb(108, 162, 224),
                Shade = Color.FromArgb(78, 128, 192),
                Eye = Color.FromArgb(18, 28, 48),
                Blush = Color.FromArgb(244, 166, 176),
                Laptop = Color.FromArgb(142, 152, 166),
                Accent = Color.FromArgb(82, 138, 212)
            },
            new SkinPalette
            {
                Id = PetSkin.Lavender,
                Name = "薰衣紫",
                ShortName = "薰衣",
                Body = Color.FromArgb(166, 142, 224),
                Shade = Color.FromArgb(134, 110, 194),
                Eye = Color.FromArgb(34, 22, 54),
                Blush = Color.FromArgb(246, 162, 194),
                Laptop = Color.FromArgb(150, 146, 164),
                Accent = Color.FromArgb(142, 114, 210)
            },
            new SkinPalette
            {
                Id = PetSkin.Obsidian,
                Name = "极夜黑",
                ShortName = "极夜",
                Body = Color.FromArgb(52, 52, 60),
                Shade = Color.FromArgb(34, 34, 40),
                Eye = Color.FromArgb(255, 184, 108),     // #FFB86C warm amber glowing eyes
                Blush = Color.FromArgb(236, 118, 128),
                Laptop = Color.FromArgb(158, 166, 180),
                Accent = Color.FromArgb(255, 170, 92)
            },
            new SkinPalette
            {
                Id = PetSkin.Gold,
                Name = "琥珀金",
                ShortName = "琥珀",
                Body = Color.FromArgb(234, 184, 80),
                Shade = Color.FromArgb(198, 146, 52),
                Eye = Color.FromArgb(46, 30, 12),
                Blush = Color.FromArgb(242, 138, 118),
                Laptop = Color.FromArgb(148, 142, 134),
                Accent = Color.FromArgb(218, 162, 48)
            }
        };

        public static SkinPalette Get(PetSkin skin)
        {
            int idx = (int)skin;
            if (idx < 0 || idx >= All.Length) return All[0];
            return All[idx];
        }

        public static SkinPalette Classic
        {
            get { return All[0]; }
        }
    }

    static class Accessories
    {
        public static readonly string[] Names = new string[]
        {
            "无", "耳机", "墨镜", "皇冠", "圣诞帽", "蝴蝶结", "贝雷帽", "小嫩芽"
        };

        public static string Name(PetAccessory acc)
        {
            int idx = (int)acc;
            if (idx < 0 || idx >= Names.Length) return Names[0];
            return Names[idx];
        }
    }

    class UiPalette
    {
        public bool IsDark;
        public Color WindowBg;
        public Color CardBg;
        public Color CardAltBg;
        public Color Border;
        public Color Text;
        public Color Subtext;
        public Color Accent;
        public Color AccentHover;
        public Color AccentSoft;
        public Color Success;
        public Color Warning;
        public Color Danger;
        public Color Hover;
        public Color SelectedBg;
        public Color SelectedText;
        public Color BubbleBg;
        public Color BubbleBorder;
        public Color BubbleText;
        public Color BubbleSubtext;
        public Color BubbleShadow;
        public Color MenuBg;
        public Color MenuBorder;
        public Color MenuHover;
        public Color MenuSeparator;
        public Color TrackBg;
    }

    static class ThemeHelper
    {
        static readonly UiPalette LightPalette = new UiPalette
        {
            IsDark = false,
            WindowBg = Color.FromArgb(250, 247, 242),      // #FAF7F2
            CardBg = Color.FromArgb(255, 255, 255),        // #FFFFFF
            CardAltBg = Color.FromArgb(244, 239, 232),
            Border = Color.FromArgb(230, 222, 212),
            Text = Color.FromArgb(40, 34, 30),
            Subtext = Color.FromArgb(120, 108, 98),
            Accent = Color.FromArgb(215, 119, 87),         // #D77757
            AccentHover = Color.FromArgb(198, 100, 68),
            AccentSoft = Color.FromArgb(252, 236, 228),
            Success = Color.FromArgb(34, 160, 107),
            Warning = Color.FromArgb(228, 152, 34),
            Danger = Color.FromArgb(224, 82, 92),
            Hover = Color.FromArgb(244, 236, 228),
            SelectedBg = Color.FromArgb(250, 228, 218),
            SelectedText = Color.FromArgb(164, 72, 42),
            BubbleBg = Color.FromArgb(250, 255, 255, 255),
            BubbleBorder = Color.FromArgb(255, 188, 96, 68),
            BubbleText = Color.FromArgb(40, 36, 34),
            BubbleSubtext = Color.FromArgb(132, 118, 108),
            BubbleShadow = Color.FromArgb(45, 0, 0, 0),
            MenuBg = Color.FromArgb(252, 250, 247),
            MenuBorder = Color.FromArgb(220, 210, 200),
            MenuHover = Color.FromArgb(248, 231, 222),
            MenuSeparator = Color.FromArgb(232, 224, 216),
            TrackBg = Color.FromArgb(236, 228, 220)
        };

        static readonly UiPalette DarkPalette = new UiPalette
        {
            IsDark = true,
            WindowBg = Color.FromArgb(28, 27, 26),         // #1C1B1A
            CardBg = Color.FromArgb(38, 36, 34),           // #262422
            CardAltBg = Color.FromArgb(46, 44, 41),
            Border = Color.FromArgb(62, 58, 54),
            Text = Color.FromArgb(242, 236, 230),
            Subtext = Color.FromArgb(168, 158, 148),
            Accent = Color.FromArgb(229, 135, 104),        // #E58768
            AccentHover = Color.FromArgb(240, 152, 122),
            AccentSoft = Color.FromArgb(68, 44, 36),
            Success = Color.FromArgb(52, 198, 136),
            Warning = Color.FromArgb(242, 178, 62),
            Danger = Color.FromArgb(240, 104, 114),
            Hover = Color.FromArgb(52, 48, 44),
            SelectedBg = Color.FromArgb(74, 48, 40),
            SelectedText = Color.FromArgb(252, 186, 156),
            BubbleBg = Color.FromArgb(246, 38, 35, 33),
            BubbleBorder = Color.FromArgb(255, 224, 132, 100),
            BubbleText = Color.FromArgb(245, 239, 234),
            BubbleSubtext = Color.FromArgb(176, 166, 156),
            BubbleShadow = Color.FromArgb(88, 0, 0, 0),
            MenuBg = Color.FromArgb(36, 34, 32),
            MenuBorder = Color.FromArgb(68, 62, 58),
            MenuHover = Color.FromArgb(68, 48, 40),
            MenuSeparator = Color.FromArgb(56, 52, 48),
            TrackBg = Color.FromArgb(54, 50, 46)
        };

        public static bool SystemUsesLightTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("AppsUseLightTheme");
                        if (v is int) return ((int)v) != 0;
                    }
                }
            }
            catch (Exception) { }
            return true;
        }

        public static bool IsDark(UiThemeMode mode)
        {
            if (mode == UiThemeMode.Dark) return true;
            if (mode == UiThemeMode.Light) return false;
            return !SystemUsesLightTheme();
        }

        public static UiPalette GetPalette(UiThemeMode mode)
        {
            return IsDark(mode) ? DarkPalette : LightPalette;
        }

        public static string ThemeName(UiThemeMode mode)
        {
            switch (mode)
            {
                case UiThemeMode.Light: return "浅色暖白";
                case UiThemeMode.Dark: return "深色炭黑";
                default: return "跟随系统";
            }
        }

        public static Color BrandColor(string brand)
        {
            if (string.IsNullOrEmpty(brand)) return Color.FromArgb(215, 119, 87);
            string b = brand.ToLowerInvariant();
            if (b.IndexOf("chatgpt") >= 0 || b.IndexOf("codex") >= 0) return Color.FromArgb(16, 163, 127);     // #10A37F
            if (b.IndexOf("antigravity") >= 0) return Color.FromArgb(91, 140, 255);                            // #5B8CFF
            if (b.IndexOf("pomodoro") >= 0) return Color.FromArgb(240, 98, 119);                               // #F06277
            return Color.FromArgb(215, 119, 87);                                                               // #D77757 Claude
        }

        public static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float r = Math.Max(0, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f));
            if (r <= 0.1f) { path.AddRectangle(rect); return path; }
            float d = r * 2f;
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    class ModernMenuColorTable : ProfessionalColorTable
    {
        readonly UiPalette p;
        public ModernMenuColorTable(UiPalette palette) { p = palette; UseSystemColors = false; }

        public override Color ToolStripDropDownBackground { get { return p.MenuBg; } }
        public override Color ImageMarginGradientBegin { get { return p.MenuBg; } }
        public override Color ImageMarginGradientMiddle { get { return p.MenuBg; } }
        public override Color ImageMarginGradientEnd { get { return p.MenuBg; } }
        public override Color MenuBorder { get { return p.MenuBorder; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return p.MenuHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return p.MenuHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return p.MenuHover; } }
        public override Color MenuItemPressedGradientBegin { get { return p.MenuHover; } }
        public override Color MenuItemPressedGradientEnd { get { return p.MenuHover; } }
        public override Color SeparatorDark { get { return p.MenuSeparator; } }
        public override Color SeparatorLight { get { return Color.Transparent; } }
        public override Color CheckBackground { get { return p.Accent; } }
        public override Color CheckSelectedBackground { get { return p.AccentHover; } }
        public override Color CheckPressedBackground { get { return p.AccentHover; } }
    }

    class ModernMenuRenderer : ToolStripProfessionalRenderer
    {
        readonly UiPalette p;
        public ModernMenuRenderer(UiPalette palette) : base(new ModernMenuColorTable(palette))
        {
            p = palette;
            RoundedEdges = true;
        }

        public UiPalette Palette { get { return p; } }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush bg = new SolidBrush(p.MenuBg))
                e.Graphics.FillRectangle(bg, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (Pen pen = new Pen(p.MenuBorder, 1f))
                e.Graphics.DrawRectangle(pen, r);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (SolidBrush bg = new SolidBrush(p.MenuBg))
                e.Graphics.FillRectangle(bg, e.AffectedBounds);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            Graphics g = e.Graphics;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            using (GraphicsPath path = ThemeHelper.RoundedRect(r, 5f))
            using (SolidBrush br = new SolidBrush(p.MenuHover))
                g.FillPath(br, path);
            g.SmoothingMode = old;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled) e.TextColor = p.Subtext;
            else if (e.Item.Selected) e.TextColor = p.IsDark ? Color.FromArgb(255, 232, 222) : p.SelectedText;
            else e.TextColor = p.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int sz = Math.Min(16, Math.Min(e.ImageRectangle.Width, e.ImageRectangle.Height));
            if (sz < 12) sz = 14;
            RectangleF box = new RectangleF(
                e.ImageRectangle.X + (e.ImageRectangle.Width - sz) / 2f,
                e.ImageRectangle.Y + (e.ImageRectangle.Height - sz) / 2f,
                sz, sz);
            using (GraphicsPath path = ThemeHelper.RoundedRect(box, 4f))
            using (SolidBrush br = new SolidBrush(p.Accent))
                g.FillPath(br, path);
            using (Pen pen = new Pen(Color.White, 1.8f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                PointF a = new PointF(box.X + sz * 0.24f, box.Y + sz * 0.52f);
                PointF b = new PointF(box.X + sz * 0.43f, box.Y + sz * 0.72f);
                PointF c = new PointF(box.X + sz * 0.78f, box.Y + sz * 0.30f);
                g.DrawLines(pen, new PointF[] { a, b, c });
            }
            g.SmoothingMode = old;
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen pen = new Pen(p.MenuSeparator, 1f))
                e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item.Enabled ? (e.Item.Selected ? p.Accent : p.Subtext) : p.MenuSeparator;
            base.OnRenderArrow(e);
        }
    }
}
