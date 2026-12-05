using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace FusionDesk
{
    /// <summary>Drawing helpers, DPI scale, fonts.</summary>
    static class Gfx
    {
        public static float Scale = 1f;
        public static string IconFont = "Segoe MDL2 Assets";
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        public static void Init()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
            using (var col = new InstalledFontCollection())
                foreach (var f in col.Families)
                    if (f.Name == "Segoe Fluent Icons") { IconFont = f.Name; break; }
        }

        public static int S(float v) { return (int)Math.Round(v * Scale); }
        public static float Sf(float v) { return v * Scale; }

        public static Font F(float px, FontStyle st) { return Font("Segoe UI", px, st); }
        public static Font Light(float px) { return Font("Segoe UI Light", px, FontStyle.Regular); }
        public static Font Semi(float px) { return Font("Segoe UI Semibold", px, FontStyle.Regular); }
        public static Font Icon(float px) { return Font(IconFont, px, FontStyle.Regular); }

        static Font Font(string family, float px, FontStyle st)
        {
            string key = family + "|" + px + "|" + (int)st;
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                f = new Font(family, Sf(px), st, GraphicsUnit.Pixel);
                fonts[key] = f;
            }
            return f;
        }

        public static void Setup(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            using (var p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static Color A(Color c, float alpha)
        {
            int a = (int)(c.A * Math.Max(0f, Math.Min(1f, alpha)));
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        public static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (var b = new SolidBrush(c)) g.DrawString(Loc.T(s), f, b, x, y);
        }

        public static void TextIn(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h, StringAlignment v)
        {
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat(StringFormatFlags.NoWrap))
            {
                sf.Alignment = h;
                sf.LineAlignment = v;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(Loc.T(s ?? ""), f, b, r, sf);
            }
        }

        public static void Bar(Graphics g, RectangleF r, float frac, Color c)
        {
            frac = Math.Max(0f, Math.Min(1f, frac));
            FillRound(g, r, r.Height / 2, Color.FromArgb(40, 255, 255, 255));
            if (frac > 0.005f)
            {
                var f = new RectangleF(r.X, r.Y, Math.Max(r.Height, r.Width * frac), r.Height);
                FillRound(g, f, r.Height / 2, c);
            }
        }

        public static void Graph(Graphics g, RectangleF r, IList<float> vals, float max, Color c)
        {
            if (vals.Count < 2 || max <= 0) return;
            int n = SysMonitor.HistoryLength;
            float step = r.Width / (n - 1);
            var pts = new List<PointF>();
            int off = n - vals.Count;
            for (int i = 0; i < vals.Count; i++)
            {
                float v = Math.Min(1f, vals[i] / max);
                pts.Add(new PointF(r.X + (off + i) * step, r.Bottom - v * r.Height));
            }
            using (var path = new GraphicsPath())
            {
                path.AddLines(pts.ToArray());
                path.AddLine(pts[pts.Count - 1], new PointF(pts[pts.Count - 1].X, r.Bottom));
                path.AddLine(new PointF(pts[pts.Count - 1].X, r.Bottom), new PointF(pts[0].X, r.Bottom));
                path.CloseFigure();
                using (var br = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2),
                    Color.FromArgb(110, c), Color.FromArgb(0, c), LinearGradientMode.Vertical))
                    g.FillPath(br, path);
            }
            using (var pen = new Pen(c, Sf(1.6f))) { pen.LineJoin = LineJoin.Round; g.DrawLines(pen, pts.ToArray()); }
        }

        public static void Image(Graphics g, Image img, RectangleF r, float radius, float alpha)
        {
            if (img == null) return;
            var state = g.Save();
            using (var p = Round(r, radius))
            {
                g.SetClip(p, CombineMode.Intersect);
                if (alpha >= 0.999f) g.DrawImage(img, r);
                else
                {
                    var cm = new ColorMatrix(); cm.Matrix33 = Math.Max(0, alpha);
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetColorMatrix(cm);
                        g.DrawImage(img, Rectangle.Round(r), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                    }
                }
            }
            g.Restore(state);
        }

        public static string Speed(double bps)
        {
            if (bps < 1024) return string.Format("{0:0} " + Loc.T("Б/с"), bps);
            if (bps < 1024 * 1024) return string.Format("{0:0.0} " + Loc.T("КБ/с"), bps / 1024);
            return string.Format("{0:0.0} " + Loc.T("МБ/с"), bps / 1024 / 1024);
        }

        public static string Time(double sec)
        {
            if (sec < 0 || double.IsNaN(sec)) sec = 0;
            var t = TimeSpan.FromSeconds(sec);
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                                     : string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }

        public static Icon AppIcon()
        {
            int sz = 32;
            using (var bmp = new Bitmap(sz, sz, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var br = new LinearGradientBrush(new Rectangle(0, 0, sz, sz),
                        Color.FromArgb(255, 90, 200, 250), Color.FromArgb(255, 140, 90, 255), 45f))
                    using (var p = Round(new RectangleF(1, 1, sz - 2, sz - 2), 8))
                        g.FillPath(br, p);
                    FillRound(g, new RectangleF(7, 6, 18, 6), 3, Color.Black);       // island
                    FillRound(g, new RectangleF(6, 23, 20, 4), 2, Color.FromArgb(160, 255, 255, 255)); // taskbar
                    FillRound(g, new RectangleF(7, 14, 8, 6), 2, Color.FromArgb(220, 255, 255, 255));  // widget
                    FillRound(g, new RectangleF(17, 14, 8, 6), 2, Color.FromArgb(220, 255, 255, 255));
                }
                IntPtr h = bmp.GetHicon();
                var ico = (Icon)System.Drawing.Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return ico;
            }
        }
    }

    /// <summary>Borderless per-pixel-alpha window.</summary>
    class LayeredForm : Form
    {
        public LayeredForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 /*WS_EX_LAYERED*/ | 0x80 /*WS_EX_TOOLWINDOW*/;
                return cp;
            }
        }

        public void Present(Bitmap bmp, Point pos)
        {
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(memDc, hBmp);
                var size = new Native.SIZE(bmp.Width, bmp.Height);
                var src = new Native.POINT(0, 0);
                var dst = new Native.POINT(pos.X, pos.Y);
                var blend = new Native.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screenDc);
                if (hBmp != IntPtr.Zero) { Native.SelectObject(memDc, old); Native.DeleteObject(hBmp); }
                Native.DeleteDC(memDc);
            }
        }
    }
}
