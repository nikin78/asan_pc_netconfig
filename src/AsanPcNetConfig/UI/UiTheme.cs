using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AsanPcNetConfig.UI
{
    public static class UiTheme
    {
        // High-contrast Asan Desktop UI design tokens
        public static readonly Color HeaderBg = Color.FromArgb(0, 86, 88);          // #005658
        public static readonly Color HeaderSubFg = Color.FromArgb(202, 232, 231);   // #CAE8E7
        public static readonly Color HeaderUtilBg = Color.FromArgb(16, 112, 114);   // #107072
        public static readonly Color HeaderUtilBord = Color.FromArgb(95, 170, 169); // #5FAAA9

        public static readonly Color AsanGreen = Color.FromArgb(0, 103, 105);       // #006769
        public static readonly Color AsanDeep = Color.FromArgb(0, 77, 79);          // #004D4F
        public static readonly Color AsanOrangeLine = Color.FromArgb(246, 139, 31); // #F68B1F
        public static readonly Color AsanOrange = Color.FromArgb(224, 112, 8);      // #E07008
        public static readonly Color AsanOrangeDeep = Color.FromArgb(191, 90, 4);   // #BF5A04

        public static readonly Color GridHeadBg = Color.FromArgb(11, 79, 81);       // #0B4F51
        public static readonly Color CanvasBg = Color.FromArgb(231, 238, 238);      // #E7EEEE
        public static readonly Color CardBg = Color.FromArgb(255, 255, 255);        // #FFFFFF
        public static readonly Color RowAltBg = Color.FromArgb(244, 248, 248);      // #F4F8F8
        public static readonly Color MetaBarBg = Color.FromArgb(237, 243, 243);     // #EDF3F3
        public static readonly Color TabInactiveBg = Color.FromArgb(217, 231, 230); // #D9E7E6

        public static readonly Color Border = Color.FromArgb(198, 212, 211);        // #C6D4D3
        public static readonly Color GridLine = Color.FromArgb(211, 223, 223);      // #D3DFDF
        public static readonly Color BorderBtn = Color.FromArgb(142, 165, 164);     // #8EA5A4

        public static readonly Color InkPrimary = Color.FromArgb(20, 34, 35);       // #142223
        public static readonly Color InkSecondary = Color.FromArgb(47, 66, 68);     // #2F4244
        public static readonly Color InkMuted = Color.FromArgb(80, 99, 101);        // #506365

        public static readonly Color DisabledBg = Color.FromArgb(241, 243, 243);    // #F1F3F3
        public static readonly Color DisabledFg = Color.FromArgb(148, 160, 162);    // #94A0A2
        public static readonly Color DisabledBorder = Color.FromArgb(192, 204, 204);// #C0CCCC

        public static readonly Color LogBg = Color.FromArgb(22, 34, 35);            // #162223
        public static readonly Color LogFg = Color.FromArgb(226, 236, 235);         // #E2ECEB

        // Semantic 5-color tokens
        public static readonly Color SemNormalFg = Color.FromArgb(0, 77, 79);
        public static readonly Color SemNormalBg = Color.FromArgb(228, 242, 241);
        public static readonly Color SemNormalBd = Color.FromArgb(95, 160, 158);

        public static readonly Color SemInfoFg = Color.FromArgb(2, 128, 168);
        public static readonly Color SemInfoBg = Color.FromArgb(226, 243, 249);
        public static readonly Color SemInfoBd = Color.FromArgb(124, 192, 214);

        public static readonly Color SemSpecialFg = Color.FromArgb(98, 36, 198);
        public static readonly Color SemSpecialBg = Color.FromArgb(242, 236, 255);
        public static readonly Color SemSpecialBd = Color.FromArgb(194, 166, 240);

        public static readonly Color SemWarnFg = Color.FromArgb(154, 71, 0);
        public static readonly Color SemWarnBg = Color.FromArgb(255, 241, 222);
        public static readonly Color SemWarnBd = Color.FromArgb(224, 156, 82);

        public static readonly Color SemErrorFg = Color.FromArgb(158, 38, 28);
        public static readonly Color SemErrorBg = Color.FromArgb(253, 236, 234);
        public static readonly Color SemErrorBd = Color.FromArgb(217, 130, 121);
        public static readonly Color BannerDangerBg = Color.FromArgb(192, 57, 43);

        // Cached Fonts (shared to prevent per-control GDI leaks)
        public static readonly Font FontTitle = new Font("맑은 고딕", 12.5f, FontStyle.Bold);
        public static readonly Font FontTabActive = new Font("맑은 고딕", 9.5f, FontStyle.Bold);
        public static readonly Font FontTabInactive = new Font("맑은 고딕", 9.5f, FontStyle.Regular);
        public static readonly Font FontBody = new Font("맑은 고딕", 9.0f, FontStyle.Regular);
        public static readonly Font FontBodyBold = new Font("맑은 고딕", 9.0f, FontStyle.Bold);
        public static readonly Font FontSmall = new Font("맑은 고딕", 8.5f, FontStyle.Regular);
        public static readonly Font FontSmallBold = new Font("맑은 고딕", 8.5f, FontStyle.Bold);
        public static readonly Font FontMono = new Font("Consolas", 8.5f, FontStyle.Regular);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static void DrawBrandEmblem(Graphics g, Rectangle bounds)
        {
            if (g == null || bounds.Width <= 4 || bounds.Height <= 4)
            {
                return;
            }

            SmoothingMode prevMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                int size = Math.Min(bounds.Width, bounds.Height);
                int left = bounds.X + (bounds.Width - size) / 2;
                int top = bounds.Y + (bounds.Height - size) / 2;

                using (SolidBrush bgBrush = new SolidBrush(AsanGreen))
                using (Pen borderPen = new Pen(HeaderUtilBord, 1.5f))
                using (GraphicsPath rounded = CreateRoundedRect(new Rectangle(left, top, size - 1, size - 1), Math.Max(4, size / 5)))
                {
                    g.FillPath(bgBrush, rounded);
                    g.DrawPath(borderPen, rounded);
                }

                // Draw custom vector network-node / shield emblem (no copyrighted logo)
                float pad = size * 0.22f;
                float cx = left + size * 0.5f;
                float cy = top + size * 0.5f;
                float topY = top + pad;
                float botY = top + size - pad;
                float leftX = left + pad;
                float rightX = left + size - pad;

                using (Pen linePen = new Pen(Color.White, Math.Max(1.6f, size * 0.065f)))
                {
                    linePen.StartCap = LineCap.Round;
                    linePen.EndCap = LineCap.Round;
                    g.DrawLine(linePen, cx, topY + 2f, leftX + 2f, botY - 2f);
                    g.DrawLine(linePen, cx, topY + 2f, rightX - 2f, botY - 2f);
                    g.DrawLine(linePen, leftX + 2f, botY - 2f, rightX - 2f, botY - 2f);
                }

                float r = Math.Max(2.2f, size * 0.09f);
                using (SolidBrush whiteBrush = new SolidBrush(Color.White))
                using (SolidBrush orangeBrush = new SolidBrush(AsanOrangeLine))
                {
                    g.FillEllipse(orangeBrush, cx - r * 1.15f, topY + 2f - r * 1.15f, r * 2.3f, r * 2.3f);
                    g.FillEllipse(whiteBrush, leftX + 2f - r, botY - 2f - r, r * 2f, r * 2f);
                    g.FillEllipse(whiteBrush, rightX - 2f - r, botY - 2f - r, r * 2f, r * 2f);
                    g.FillEllipse(orangeBrush, cx - r * 0.7f, cy + size * 0.03f - r * 0.7f, r * 1.4f, r * 1.4f);
                }
            }
            finally
            {
                g.SmoothingMode = prevMode;
            }
        }

        public static Icon CreateWindowIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                DrawBrandEmblem(g, new Rectangle(0, 0, 32, 32));
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public static GraphicsPath CreateRoundedRect(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Max(2, radius * 2);
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            Rectangle arc = new Rectangle(rect.Location, new Size(d, d));

            path.AddArc(arc, 180, 90);
            arc.X = rect.Right - d;
            path.AddArc(arc, 270, 90);
            arc.Y = rect.Bottom - d;
            path.AddArc(arc, 0, 90);
            arc.X = rect.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static string GetWindowsDisplayName()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false))
                {
                    if (key != null)
                    {
                        string buildRaw = Convert.ToString(key.GetValue("CurrentBuildNumber")) ?? String.Empty;
                        int buildNum;
                        string osFamily = (Int32.TryParse(buildRaw.Trim(), out buildNum) && buildNum >= 22000)
                            ? "Windows 11"
                            : "Windows 10";
                        string displayVersion = (Convert.ToString(key.GetValue("DisplayVersion")) ?? String.Empty).Trim();
                        if (!String.IsNullOrEmpty(displayVersion))
                        {
                            return String.Format("{0} ({1})", osFamily, displayVersion);
                        }

                        return osFamily;
                    }
                }
            }
            catch
            {
            }

            return "Windows 10 / 11";
        }
    }
}
