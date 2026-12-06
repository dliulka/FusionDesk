using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace FusionDesk
{
    /// <summary>
    /// The gallery: the pictures and GIFs the user keeps for backgrounds. It is a folder on this computer, Pictures\FusionDesk
    /// unless settings.ini names another one in gallery.folder, with two tabs: Photos (JPEG, PNG and BMP) and GIFs, each a
    /// folder of its own. The island shows the files as thumbnails, and a click makes one the background.
    /// </summary>
    static class Gallery
    {
        /// <summary>How many thumbnails a page of the gallery shows.</summary>
        public const int PerPage = 8;

        /// <summary>The most files a tab lists.</summary>
        const int MaxItems = 400;

        static readonly string[] photoExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };
        static readonly Dictionary<string, Image> thumbs = new Dictionary<string, Image>();

        /// <summary>
        /// The gallery's folder: Pictures\FusionDesk in the user's own folder, on this computer's disk (not in a cloud-synced
        /// Pictures folder), unless settings.ini names another one in gallery.folder.
        /// </summary>
        public static string Root(Settings s)
        {
            string custom = s.Get("gallery.folder", "");
            return custom.Length > 0 ? custom : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures", "FusionDesk");
        }

        /// <summary>The folder of a tab: Photos, or GIFs.</summary>
        public static string TabFolder(Settings s, bool gifs)
        {
            return Path.Combine(Root(s), gifs ? "GIFs" : "Photos");
        }

        /// <summary>The files of a tab's folder, by name. Empty when the folder is missing.</summary>
        public static List<string> Items(string folder, bool gifs)
        {
            var list = new List<string>();
            try
            {
                if (Directory.Exists(folder))
                    foreach (var file in Directory.GetFiles(folder))
                        if (IsOfTab(file, gifs)) list.Add(file);
            }
            catch (Exception ex) { Program.Log("GALLERY", ex); }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            if (list.Count > MaxItems) list.RemoveRange(MaxItems, list.Count - MaxItems);
            return list;
        }

        /// <summary>
        /// Copies files into a tab's folder, and counts the copies and the files left out. A file is left out when it is not
        /// of the tab's kind, cannot be used as a background, or is already in the folder. A name the folder has is taken by
        /// the copy as "name (2).jpg", so nothing is overwritten.
        /// </summary>
        public static void Add(IEnumerable<string> files, string folder, bool gifs, out int added, out int skipped)
        {
            added = 0;
            skipped = 0;
            Directory.CreateDirectory(folder);
            string full = Path.GetFullPath(folder).TrimEnd('\\');
            foreach (var file in files)
            {
                try
                {
                    bool inFolder = string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), full, StringComparison.OrdinalIgnoreCase);
                    if (inFolder || !IsOfTab(file, gifs) || !Usable(file, gifs)) { skipped++; continue; }
                    File.Copy(file, Unique(folder, Path.GetFileName(file)));
                    added++;
                }
                catch (Exception ex) { Program.Log("GALLERY", ex); skipped++; }
            }
        }

        /// <summary>True for a file of the tab's kind: a GIF for the GIFs tab, a JPEG, PNG or BMP for the Photos tab.</summary>
        static bool IsOfTab(string file, bool gifs)
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            return gifs ? ext == ".gif" : Array.IndexOf(photoExtensions, ext) >= 0;
        }

        /// <summary>
        /// True when the file can be used: a GIF that a background may be (at most 8 MB and 2048 px), or a picture that opens.
        /// </summary>
        static bool Usable(string file, bool gifs)
        {
            try
            {
                if (gifs) Look.CheckGif(file);
                else using (Image.FromFile(file)) { }
                return true;
            }
            catch (InvalidDataException) { return false; }
            catch (Exception ex) { Program.Log("GALLERY", ex); return false; }
        }

        /// <summary>A name that the folder does not have yet: the name itself, or "name (2).jpg", "name (3).jpg" and so on.</summary>
        static string Unique(string folder, string name)
        {
            string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
            string target = Path.Combine(folder, name);
            for (int n = 2; File.Exists(target); n++) target = Path.Combine(folder, stem + " (" + n + ")" + ext);
            return target;
        }

        /// <summary>A thumbnail of a picture, made once and kept until ForgetThumbs. Null when the file cannot be read.</summary>
        public static Image Thumb(string path, int w, int h)
        {
            Image t;
            if (thumbs.TryGetValue(path, out t)) return t;
            t = null;
            try
            {
                using (var src = Image.FromFile(path))
                using (var small = src.GetThumbnailImage(w, h, null, IntPtr.Zero))
                    t = new Bitmap(small);   // a copy, so the file is not kept open
            }
            catch (Exception ex) { Program.Log("GALLERY", ex); }
            thumbs[path] = t;
            return t;
        }

        /// <summary>Drops the thumbnails: the next view reads the files again.</summary>
        public static void ForgetThumbs()
        {
            foreach (var t in thumbs.Values) if (t != null) t.Dispose();
            thumbs.Clear();
        }

        /// <summary>The picture, scaled to cover r and cropped to its middle.</summary>
        public static void DrawCover(Graphics g, Image img, RectangleF r)
        {
            float k = Math.Max(r.Width / img.Width, r.Height / img.Height);
            float w = r.Width / k, h = r.Height / k;
            g.DrawImage(img, r, new RectangleF((img.Width - w) / 2f, (img.Height - h) / 2f, w, h), GraphicsUnit.Pixel);
        }

        /// <summary>
        /// Makes a file of the gallery the background of a profile: a GIF stays animated, any other picture becomes a still
        /// photo (scaled down, as the photos from the file dialog are).
        /// </summary>
        public static void Apply(Settings s, string profile, string path)
        {
            if (path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) Look.SetGif(s, profile, path);
            else Look.SetPhoto(s, profile, path);
        }

        /// <summary>The last two parts of a folder's path, for a caption.</summary>
        public static string ShortPath(string folder)
        {
            string[] parts = folder.TrimEnd('\\').Split('\\');
            return parts.Length <= 2 ? folder : "…\\" + parts[parts.Length - 2] + "\\" + parts[parts.Length - 1];
        }
    }
}
