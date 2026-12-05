using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace FusionDesk
{
    /// <summary>
    /// How the island looks. There are two profiles: "normal", and "game" (the island while a fullscreen game runs).
    /// Each has a colour, a transparency, a style and an optional photo behind the colour. Kept in settings.ini.
    /// </summary>
    static class Look
    {
        public static readonly string[] Styles = { "glass", "matte", "drop", "flat", "neon" };

        static readonly Dictionary<string, Bitmap> photos = new Dictionary<string, Bitmap>();

        public static string ProfileOf(bool inGame) { return inGame ? "game" : "normal"; }

        /// <summary>The colour of the surface (black by default, as before).</summary>
        public static Color Tint(Settings s, string p)
        {
            return s.GetColor("look." + p + ".tint", Color.FromArgb(255, 0, 0, 0));
        }

        /// <summary>The most a surface can be made see-through, percent.</summary>
        public const int MaxTransparency = 85;

        /// <summary>How see-through the surface is, 0..MaxTransparency percent. The game profile was always more transparent.</summary>
        public static int Transparency(Settings s, string p)
        {
            return Math.Max(0, Math.Min(MaxTransparency, s.GetInt("look." + p + ".transparency", p == "game" ? 16 : 1)));
        }

        public static string Style(Settings s, string p)
        {
            string v = s.Get("look." + p + ".style", "glass");
            return Array.IndexOf(Styles, v) >= 0 ? v : "glass";
        }

        /// <summary>
        /// The chosen photo, decoded once and kept until it changes; null when there is none. The game look without a photo
        /// of its own shows the normal one: an empty game look is hardly a look at all.
        /// </summary>
        public static Bitmap Photo(Settings s, string p)
        {
            string name = PhotoName(s, p);
            if (name.Length == 0) return null;
            Bitmap b;
            if (photos.TryGetValue(name, out b)) return b;
            b = null;
            try
            {
                using (var src = new Bitmap(Path.Combine(Settings.Dir, name)))
                    b = new Bitmap(src);   // a copy, so the file is not kept open
            }
            catch (Exception ex) { Program.Log("LOOK", ex); }
            photos[name] = b;
            return b;
        }

        /// <summary>The file name of a profile's photo: its own, or for the game look the normal one when it has none.</summary>
        static string PhotoName(Settings s, string p)
        {
            string name = s.Get("look." + p + ".photo", "");
            if (name.Length == 0 && p == "game") name = s.Get("look.normal.photo", "");
            return name;
        }

        /// <summary>
        /// Copies a picture into the settings folder (scaled down to 1024 px) and makes it the profile's photo. A flat style
        /// covers a photo almost completely, so a profile that is flat turns to glass with its first photo.
        /// </summary>
        public static void SetPhoto(Settings s, string p, string source)
        {
            string name = "bg-" + p + ".jpg";
            using (var src = new Bitmap(source))
            {
                float k = Math.Min(1f, 1024f / Math.Max(src.Width, src.Height));
                int w = Math.Max(1, (int)(src.Width * k)), h = Math.Max(1, (int)(src.Height * k));
                Directory.CreateDirectory(Settings.Dir);
                using (var small = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, w, h);
                    }
                    small.Save(Path.Combine(Settings.Dir, name), ImageFormat.Jpeg);
                }
            }
            s.Put("look." + p + ".photo", name);
            if (s.Get("look." + p + ".style", "") == "flat") s.Put("look." + p + ".style", "glass");
            s.Save();
            KeepCopy(s, name);
            Forget();
        }

        public static void ClearPhoto(Settings s, string p)
        {
            string name = s.Get("look." + p + ".photo", "");
            s.Put("look." + p + ".photo", "");
            s.Save();
            Forget();
            try { if (name.Length > 0) File.Delete(Path.Combine(Settings.Dir, name)); } catch { }
            try { if (name.Length > 0) File.Delete(Path.Combine(s.BackupFolder, name)); } catch { }
        }

        /// <summary>A copy of the photo in the backup folder, so that it comes back if the settings folder is lost.</summary>
        static void KeepCopy(Settings s, string name)
        {
            try
            {
                Directory.CreateDirectory(s.BackupFolder);
                File.Copy(Path.Combine(Settings.Dir, name), Path.Combine(s.BackupFolder, name), true);
            }
            catch (Exception ex) { Program.Log("LOOK", ex); }
        }

        /// <summary>Drops the decoded photos: the next frame decodes the files again.</summary>
        static void Forget()
        {
            foreach (var b in photos.Values) if (b != null) b.Dispose();
            photos.Clear();
        }

        /// <summary>
        /// Paints the island's surface inside r: the photo (if any), the tint over it at the opacity, then the style's
        /// sheen or rim. opacity 0..1 (1 = the colour fully covers the photo).
        /// </summary>
        public static void Paint(Graphics g, RectangleF r, float radius, Color tint, float opacity, string style, Bitmap photo, Color edge)
        {
            opacity = Math.Max(0f, Math.Min(1f, opacity));
            var state = g.Save();
            using (var clip = Gfx.Round(r, radius))
            {
                g.SetClip(clip, CombineMode.Replace);
                if (photo != null) DrawCover(g, photo, r);
                float fill = style == "flat" ? Math.Max(opacity, 0.92f) : opacity;
                using (var b = new SolidBrush(Gfx.A(tint, fill))) g.FillRectangle(b, r);
                if (style == "glass")
                {
                    var sheen = new RectangleF(r.X, r.Y, r.Width, r.Height * 0.55f);
                    using (var b = new LinearGradientBrush(sheen, Color.FromArgb(50, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                        g.FillRectangle(b, sheen);
                }
                else if (style == "matte")
                {
                    using (var b = new LinearGradientBrush(r, Color.FromArgb(34, 255, 255, 255), Color.FromArgb(40, 0, 0, 0), LinearGradientMode.Vertical))
                        g.FillRectangle(b, r);
                }
                else if (style == "drop")
                {
                    var hi = new RectangleF(r.X, r.Y, r.Width * 0.7f, r.Height * 0.9f);
                    using (var b = new LinearGradientBrush(hi, Color.FromArgb(80, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.ForwardDiagonal))
                        g.FillRectangle(b, hi);
                }
            }
            g.Restore(state);

            Color line = Color.FromArgb(34, 255, 255, 255);
            float w = 1f;
            if (style == "neon") { line = Gfx.A(edge, 0.9f); w = Gfx.Sf(1.6f); }
            else if (style == "drop") line = Color.FromArgb(70, 255, 255, 255);
            else if (style == "flat") line = Color.FromArgb(0, 0, 0, 0);
            if (line.A > 0)
                using (var p = Gfx.Round(r, radius))
                using (var pen = new Pen(line, w))
                    g.DrawPath(pen, p);
        }

        /// <summary>The darkest the brightness slider goes: a little above black, so the hue is still there at the bottom.</summary>
        public const double MinBright = 0.04;

        static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        static int ToByte(double v) { return (int)Math.Round(Clamp01(v) * 255); }

        /// <summary>The colour with the given hue (degrees), saturation and brightness (saturation and brightness 0..1).</summary>
        public static Color FromHsv(double hue, double sat, double val)
        {
            double h = ((hue % 360) + 360) % 360, s = Clamp01(sat), v = Clamp01(val);
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromArgb(255, ToByte(r + m), ToByte(g + m), ToByte(b + m));
        }

        /// <summary>The hue (degrees), saturation and brightness of a colour.</summary>
        public static void ToHsv(Color col, out double hue, out double sat, out double val)
        {
            double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            val = max;
            sat = max <= 0 ? 0 : d / max;
            hue = 0;
            if (d <= 0) return;
            if (max == r) hue = 60 * (((g - b) / d) % 6);
            else if (max == g) hue = 60 * ((b - r) / d + 2);
            else hue = 60 * ((r - g) / d + 4);
            if (hue < 0) hue += 360;
        }

        static Bitmap wheel;

        /// <summary>
        /// The colour wheel: the hue round the edge, the saturation towards the edge, full brightness; transparent outside
        /// the circle. Made once and kept.
        /// </summary>
        public static Bitmap Wheel()
        {
            if (wheel != null) return wheel;
            const int n = 256;
            const double half = n / 2.0;
            var px = new int[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    double dx = x + 0.5 - half, dy = y + 0.5 - half;
                    double d = Math.Sqrt(dx * dx + dy * dy) / half;   // 0 in the middle, 1 at the rim
                    double edge = Math.Min(1.0, (1 - d) * half);     // about a pixel of soft edge
                    if (edge <= 0) continue;                          // outside the circle: stays transparent
                    double hue = Math.Atan2(dy, dx) * 180 / Math.PI;
                    px[y * n + x] = Color.FromArgb((int)Math.Round(edge * 255), FromHsv(hue, Math.Min(1, d), 1)).ToArgb();
                }
            }
            var bmp = new Bitmap(n, n, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            System.Runtime.InteropServices.Marshal.Copy(px, 0, data.Scan0, px.Length);
            bmp.UnlockBits(data);
            wheel = bmp;
            return bmp;
        }

        /// <summary>The photo, scaled to cover r and cropped to its middle.</summary>
        static void DrawCover(Graphics g, Bitmap img, RectangleF r)
        {
            float k = Math.Max(r.Width / img.Width, r.Height / img.Height);
            float w = r.Width / k, h = r.Height / k;
            g.DrawImage(img, r, new RectangleF((img.Width - w) / 2f, (img.Height - h) / 2f, w, h), GraphicsUnit.Pixel);
        }
    }
}
