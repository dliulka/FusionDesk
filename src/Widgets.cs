using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FusionDesk
{
    /// <summary>Rainmeter-style desktop widget: draggable, pinned to the desktop, per-pixel alpha.</summary>
    abstract class Widget : LayeredForm
    {
        public readonly string Id;
        public readonly string Title;
        protected readonly Settings S;
        protected int W, H;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        public event EventHandler Changed;

        protected static readonly CultureInfo Ru = new CultureInfo("ru-RU");
        protected static readonly Color Fg = Color.White;
        protected static readonly Color Dim = Color.FromArgb(160, 255, 255, 255);

        protected Widget(string id, string title, Settings s, int w, int h, int defaultTop)
        {
            Id = id; Title = title; S = s; W = w; H = h;
            Size = new Size(w, h);

            var wa = Screen.PrimaryScreen.WorkingArea;
            int x = s.GetInt("widget." + id + ".x", int.MinValue);
            int y = s.GetInt("widget." + id + ".y", int.MinValue);
            bool onScreen = false;
            foreach (var sc in Screen.AllScreens)
                if (sc.WorkingArea.Contains(new Point(x + 10, y + 10))) onScreen = true;
            if (!onScreen)
            {
                x = wa.Right - w - Gfx.S(24);
                y = wa.Top + Gfx.S(250) + defaultTop;
            }
            Location = new Point(x, y);

            menu.Items.Add("Скрыть «" + title + "»", null, delegate { Enabled2 = false; Hide(); if (Changed != null) Changed(this, EventArgs.Empty); });
            var lockItem = new ToolStripMenuItem("Заблокировать позиции виджетов");
            lockItem.Click += delegate { S.SetBool("widgets.locked", !S.GetBool("widgets.locked", false)); };
            menu.Opening += delegate { lockItem.Checked = S.GetBool("widgets.locked", false); };
            menu.Items.Add(lockItem);
        }

        public bool Enabled2
        {
            get { return S.GetBool("widget." + Id + ".enabled", DefaultEnabled); }
            set { S.SetBool("widget." + Id + ".enabled", value); }
        }

        protected virtual bool DefaultEnabled { get { return true; } }

        protected Color Accent { get { return S.GetColor("accent", Color.FromArgb(255, 90, 200, 250)); } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Owned by the desktop window: survives Win+D like Rainmeter skins.
            var progman = Native.FindWindow("Progman", null);
            if (progman != IntPtr.Zero) Native.SetOwner(Handle, progman);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x46 /*WM_WINDOWPOSCHANGING*/)
            {
                var wp = (Native.WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(Native.WINDOWPOS));
                wp.hwndInsertAfter = new IntPtr(1); // HWND_BOTTOM
                wp.flags &= ~0x4u;                    // clear SWP_NOZORDER
                Marshal.StructureToPtr(wp, m.LParam, false);
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && !S.GetBool("widgets.locked", false))
            {
                Native.ReleaseCapture();
                Native.SendMessage(Handle, 0xA1 /*WM_NCLBUTTONDOWN*/, new IntPtr(2) /*HTCAPTION*/, IntPtr.Zero);
                S.SetInt("widget." + Id + ".x", Left);
                S.SetInt("widget." + Id + ".y", Top);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right) menu.Show(Cursor.Position);
        }

        public void RenderNow()
        {
            if (!Visible) return;
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g);
                    var r = new RectangleF(0.5f, 0.5f, W - 1, H - 1);
                    Gfx.FillRound(g, r, Gfx.Sf(18), Color.FromArgb(190, 14, 14, 18));
                    using (var p = Gfx.Round(r, Gfx.Sf(18)))
                    using (var pen = new Pen(Color.FromArgb(36, 255, 255, 255), 1f))
                        g.DrawPath(pen, p);
                    Draw(g);
                }
                Present(bmp, Location);
            }
        }

        protected void Header(Graphics g, string text)
        {
            Gfx.Text(g, text.ToUpper(Ru), Gfx.Semi(11), Dim, Gfx.Sf(18), Gfx.Sf(12));
        }

        protected abstract void Draw(Graphics g);
    }

    class DiskWidget : Widget
    {
        public DiskWidget(Settings s) : base("disks", "Диски", s, Gfx.S(300), Gfx.S(44 + 44 * Math.Max(1, Count())), 0) { }

        protected override bool DefaultEnabled { get { return false; } }

        static List<DriveInfo> Drives()
        {
            var l = new List<DriveInfo>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                    if (d.DriveType == DriveType.Fixed && d.IsReady) l.Add(d);
            }
            catch { }
            return l;
        }

        static int Count() { return Math.Min(6, Drives().Count); }

        protected override void Draw(Graphics g)
        {
            Header(g, "Диски");
            float x = Gfx.Sf(18), w = W - Gfx.Sf(36), y = Gfx.Sf(34);
            int i = 0;
            foreach (var d in Drives())
            {
                if (i++ >= 6) break;
                double total = d.TotalSize / 1073741824.0, free = d.TotalFreeSpace / 1073741824.0;
                string name = d.Name.TrimEnd('\\');
                try { if (!string.IsNullOrEmpty(d.VolumeLabel)) name += "  " + d.VolumeLabel; } catch { }
                Gfx.Text(g, name, Gfx.F(13, FontStyle.Regular), Fg, x, y);
                Gfx.TextIn(g, string.Format("свободно {0:0} из {1:0} ГБ", free, total), Gfx.F(12, FontStyle.Regular), Dim,
                    new RectangleF(x, y, w, Gfx.Sf(20)), StringAlignment.Far, StringAlignment.Near);
                float frac = (float)((total - free) / Math.Max(0.001, total));
                Gfx.Bar(g, new RectangleF(x, y + Gfx.Sf(22), w, Gfx.Sf(6)), frac,
                    frac > 0.9f ? Color.FromArgb(255, 255, 90, 90) : Accent);
                y += Gfx.Sf(44);
            }
        }
    }
}