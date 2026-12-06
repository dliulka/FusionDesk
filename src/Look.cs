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
    /// Each has a colour, a transparency, a style and an optional background behind the colour: a still photo or an
    /// animated GIF. Kept in settings.ini.
    /// </summary>
    static class Look
    {
        public static readonly string[] Styles = { "glass", "matte", "drop", "flat", "neon" };

        static readonly Dictionary<string, Image> photos = new Dictionary<string, Image>();
        static readonly Dictionary<string, GifClip> clips = new Dictionary<string, GifClip>();

        /// <summary>The largest GIF kept as a background, in bytes.</summary>
        public const long MaxGifBytes = 8L * 1024 * 1024;

        /// <summary>The largest side of a GIF kept as a background, in px.</summary>
        public const int MaxGifSide = 2048;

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

        /// <summary>What the profile's background is: "none", "photo" (a still picture) or "gif" (an animated one).</summary>
        public static string KindOf(Settings s, string p)
        {
            string name = s.Get("look." + p + ".photo", "");
            if (name.Length == 0) return "none";
            return name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ? "gif" : "photo";
        }

        /// <summary>
        /// The chosen background, decoded once and kept until it changes; null when there is none. An animated GIF is
        /// shown at the frame that is due now. The game look without a background of its own shows the normal one: an
        /// empty game look is hardly a look at all.
        /// </summary>
        public static Image Photo(Settings s, string p)
        {
            string name = PhotoName(s, p);
            if (name.Length == 0) return null;
            Image b;
            if (!photos.TryGetValue(name, out b))
            {
                b = null;
                try
                {
                    if (name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) b = LoadGif(name);
                    else
                    {
                        using (var src = new Bitmap(Path.Combine(Settings.Dir, name)))
                            b = new Bitmap(src);   // a copy, so the file is not kept open
                    }
                }
                catch (Exception ex) { Program.Log("LOOK", ex); }
                photos[name] = b;
            }
            GifClip clip;
            if (b != null && clips.TryGetValue(name, out clip)) clip.Show(Environment.TickCount);
            return b;
        }

        /// <summary>
        /// Opens an animated GIF from the settings folder. The file stays open while the image is in use, so Forget lets
        /// it go before the file is changed. A GIF with one frame is a still picture and gets no clip.
        /// </summary>
        static Image LoadGif(string name)
        {
            var img = Image.FromFile(Path.Combine(Settings.Dir, name));
            int frames = img.GetFrameCount(FrameDimension.Time);
            if (frames > 1) clips[name] = new GifClip(img, frames);
            return img;
        }

        /// <summary>True when the profile's background is an animated GIF and its next frame is due.</summary>
        public static bool GifFrameDue(Settings s, string p)
        {
            GifClip clip;
            string name = PhotoName(s, p);
            return name.Length > 0 && clips.TryGetValue(name, out clip) && clip.IsDue(Environment.TickCount);
        }

        /// <summary>The file name of a profile's background: its own, or for the game look the normal one when it has none.</summary>
        static string PhotoName(Settings s, string p)
        {
            string name = s.Get("look." + p + ".photo", "");
            if (name.Length == 0 && p == "game") name = s.Get("look.normal.photo", "");
            return name;
        }

        /// <summary>
        /// Copies a picture into the settings folder (scaled down to 1024 px) and makes it the profile's background. A flat style
        /// covers a photo almost completely, so a profile that is flat turns to glass with its first photo.
        /// </summary>
        public static void SetPhoto(Settings s, string p, string source)
        {
            Forget();
            string name = "bg-" + p + ".jpg";
            string old = s.Get("look." + p + ".photo", "");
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
            if (old.Length > 0 && old != name) Delete(s, old);   // an animated GIF that this picture replaces
            s.Put("look." + p + ".photo", name);
            if (s.Get("look." + p + ".style", "") == "flat") s.Put("look." + p + ".style", "glass");
            s.Save();
            KeepCopy(s, name);
            Forget();
        }

        /// <summary>
        /// Copies an animated GIF into the settings folder as it is, so that its frames and their delays play as they were made,
        /// and makes it the profile's background. It must be a GIF of at most 8 MB and 2048 px.
        /// </summary>
        public static void SetGif(Settings s, string p, string source)
        {
            CheckGif(source);
            Forget();   // the island may still hold the old GIF open
            Directory.CreateDirectory(Settings.Dir);
            string name = "bg-" + p + ".gif";
            string old = s.Get("look." + p + ".photo", "");
            File.Copy(source, Path.Combine(Settings.Dir, name), true);
            if (old.Length > 0 && old != name) Delete(s, old);   // a still picture that this GIF replaces
            s.Put("look." + p + ".photo", name);
            if (s.Get("look." + p + ".style", "") == "flat") s.Put("look." + p + ".style", "glass");
            s.Save();
            KeepCopy(s, name);
            Forget();
        }

        /// <summary>
        /// Throws unless the file can be a background GIF: a GIF by its first six bytes, at most 8 MB, and 2048 px on a side.
        /// The message says what is wrong.
        /// </summary>
        public static void CheckGif(string source)
        {
            if (new FileInfo(source).Length > MaxGifBytes) throw new InvalidDataException("The GIF is larger than 8 MB.");
            var head = new byte[6];
            using (var fs = File.OpenRead(source))
            {
                if (fs.Read(head, 0, head.Length) != head.Length) throw new InvalidDataException("The file is not a GIF.");
            }
            string sig = System.Text.Encoding.ASCII.GetString(head);
            if (sig != "GIF87a" && sig != "GIF89a") throw new InvalidDataException("The file is not a GIF.");
            using (var test = Image.FromFile(source))
            {
                if (test.Width > MaxGifSide || test.Height > MaxGifSide) throw new InvalidDataException("The GIF is larger than 2048 px.");
            }
        }

        public static void ClearPhoto(Settings s, string p)
        {
            string name = s.Get("look." + p + ".photo", "");
            s.Put("look." + p + ".photo", "");
            s.Save();
            Forget();
            if (name.Length > 0) Delete(s, name);
        }

        /// <summary>Removes a background file from the settings folder, and its copy from the backup folder.</summary>
        static void Delete(Settings s, string name)
        {
            try { File.Delete(Path.Combine(Settings.Dir, name)); } catch { }
            try { File.Delete(Path.Combine(s.BackupFolder, name)); } catch { }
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

        /// <summary>Drops the decoded backgrounds: the next frame decodes the files again, and the files are free to change.</summary>
        static void Forget()
        {
            foreach (var b in photos.Values) if (b != null) b.Dispose();
            photos.Clear();
            clips.Clear();
        }

        /// <summary>
        /// Paints the island's surface inside r: the background (if any), the tint over it at the opacity, then the style's
        /// sheen or rim. opacity 0..1 (1 = the colour fully covers the background).
        /// </summary>
        public static void Paint(Graphics g, RectangleF r, float radius, Color tint, float opacity, string style, Image photo, Color edge)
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

        /// <summary>The background, scaled to cover r and cropped to its middle.</summary>
        static void DrawCover(Graphics g, Image img, RectangleF r)
        {
            float k = Math.Max(r.Width / img.Width, r.Height / img.Height);
            float w = r.Width / k, h = r.Height / k;
            g.DrawImage(img, r, new RectangleF((img.Width - w) / 2f, (img.Height - h) / 2f, w, h), GraphicsUnit.Pixel);
        }
    }

    /// <summary>
    /// An animated GIF: the delay of each frame, and the frame that was shown last. Frames are chosen by the time of the
    /// tick count, so the animation runs at the pace the GIF was made for, whatever the redraws.
    /// </summary>
    sealed class GifClip
    {
        readonly Image image;
        readonly int[] delays;   // ms per frame
        readonly int length;     // ms for the whole animation
        readonly int start;      // Environment.TickCount when the animation began
        int shown = -1;

        public GifClip(Image image, int frames)
        {
            this.image = image;
            delays = new int[frames];
            for (int i = 0; i < frames; i++) delays[i] = 100;
            try
            {
                // PropertyTagFrameDelay (0x5100): one 4-byte number per frame, in 1/100 s
                var item = image.GetPropertyItem(0x5100);
                for (int i = 0; i < frames && (i + 1) * 4 <= item.Value.Length; i++)
                {
                    int cs = BitConverter.ToInt32(item.Value, i * 4);
                    delays[i] = cs <= 1 ? 100 : cs * 10;   // browsers show a delay of 0 or 1 as 100 ms
                }
            }
            catch (Exception) { }
            int total = 0;
            foreach (int d in delays) total += d;
            length = total;
            start = Environment.TickCount;
        }

        /// <summary>The frame that is due at this tick count.</summary>
        int FrameAt(int ticks)
        {
            int t = (ticks - start) % length;
            if (t < 0) t += length;
            int acc = 0;
            for (int i = 0; i < delays.Length; i++)
            {
                acc += delays[i];
                if (t < acc) return i;
            }
            return delays.Length - 1;
        }

        /// <summary>True when the frame due at this tick count is not the one shown.</summary>
        public bool IsDue(int ticks) { return FrameAt(ticks) != shown; }

        /// <summary>Shows the frame that is due at this tick count.</summary>
        public void Show(int ticks)
        {
            int f = FrameAt(ticks);
            if (f == shown) return;
            image.SelectActiveFrame(FrameDimension.Time, f);
            shown = f;
        }
    }
}
