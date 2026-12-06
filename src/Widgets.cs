using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace FusionDesk
{
    /// <summary>
    /// A widget of the Dynamic Island: its readouts, drawn as a card under the expanded island. The widgets have no windows
    /// of their own on the desktop; the switches in the settings window choose which of them the island shows.
    /// </summary>
    abstract class Widget
    {
        public readonly string Id;
        public readonly string Title;
        protected readonly Settings S;

        protected static readonly CultureInfo Ru = new CultureInfo("ru-RU");
        protected static readonly Color Fg = Color.White;
        protected static readonly Color Dim = Color.FromArgb(160, 255, 255, 255);

        protected Widget(string id, string title, Settings s)
        {
            Id = id; Title = title; S = s;
        }

        /// <summary>The widget's switch: whether the island shows it.</summary>
        public bool Enabled2
        {
            get { return S.GetBool("widget." + Id + ".enabled", DefaultEnabled); }
            set { S.SetBool("widget." + Id + ".enabled", value); }
        }

        protected virtual bool DefaultEnabled { get { return true; } }

        protected Color Accent { get { return S.GetColor("accent", Color.FromArgb(255, 90, 200, 250)); } }

        /// <summary>Brings the content up to date before it is drawn. A widget with changing data reads it here.</summary>
        protected virtual void Prepare() { }

        /// <summary>The height of the card's content in device pixels, as it is after Prepare.</summary>
        public abstract int ContentHeight { get; }

        /// <summary>Draws the content at the origin of g, in a card this many device pixels wide.</summary>
        public void PaintTo(Graphics g, float width)
        {
            Prepare();
            Draw(g, width);
        }

        protected void Header(Graphics g, string text)
        {
            Gfx.Text(g, text.ToUpper(Ru), Gfx.Semi(11), Dim, Gfx.Sf(18), Gfx.Sf(12));
        }

        protected abstract void Draw(Graphics g, float width);
    }

    class DiskWidget : Widget
    {
        /// <summary>The most drives the card shows: the card keeps a height that fits under the island.</summary>
        public const int MaxRows = 4;

        static List<DriveInfo> cache = new List<DriveInfo>();
        static DateTime cachedAt = DateTime.MinValue;

        public DiskWidget(Settings s) : base("disks", "Disks", s) { }

        protected override bool DefaultEnabled { get { return false; } }

        public override int ContentHeight
        {
            get { return Gfx.S(44 + 44 * Math.Max(1, Math.Min(MaxRows, Drives().Count))); }
        }

        /// <summary>The fixed drives that are ready. Asked once a second: the island draws many frames a second.</summary>
        static List<DriveInfo> Drives()
        {
            if ((DateTime.Now - cachedAt).TotalSeconds < 1) return cache;
            var l = new List<DriveInfo>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                    if (d.DriveType == DriveType.Fixed && d.IsReady) l.Add(d);
            }
            catch { }
            cache = l;
            cachedAt = DateTime.Now;
            return l;
        }

        protected override void Draw(Graphics g, float width)
        {
            Header(g, "Disks");
            float x = Gfx.Sf(18), w = width - Gfx.Sf(36), y = Gfx.Sf(34);
            int i = 0;
            foreach (var d in Drives())
            {
                if (i++ >= MaxRows) break;
                double total = d.TotalSize / 1073741824.0, free = d.TotalFreeSpace / 1073741824.0;
                string name = d.Name.TrimEnd('\\');
                try { if (!string.IsNullOrEmpty(d.VolumeLabel)) name += "  " + d.VolumeLabel; } catch { }
                Gfx.Text(g, name, Gfx.F(13, FontStyle.Regular), Fg, x, y);
                Gfx.TextIn(g, string.Format("{0:0} of {1:0} GB free", free, total), Gfx.F(12, FontStyle.Regular), Dim,
                    new RectangleF(x, y, w, Gfx.Sf(20)), StringAlignment.Far, StringAlignment.Near);
                float frac = (float)((total - free) / Math.Max(0.001, total));
                Gfx.Bar(g, new RectangleF(x, y + Gfx.Sf(22), w, Gfx.Sf(6)), frac,
                    frac > 0.9f ? Color.FromArgb(255, 255, 90, 90) : Accent);
                y += Gfx.Sf(44);
            }
        }
    }
}
