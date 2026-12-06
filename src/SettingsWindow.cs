using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace FusionDesk
{
    /// <summary>What the settings window asks of the program.</summary>
    interface ISettingsHost
    {
        /// <summary>A setting was saved (Settings holds the new value): the program applies it now.</summary>
        void Applied(string key);

        /// <summary>An action that is not a setting: "open-folder", "update" or "exit".</summary>
        void Run(string action);

        /// <summary>Whether FusionDesk starts with Windows (the logon task).</summary>
        bool Autostart { get; set; }

        /// <summary>The newer release that GitHub reported (its tag), or null while this program is the newest.</summary>
        string UpdateTag { get; }
    }

    /// <summary>
    /// The settings window, opened with the gear on the island. It uses the island's own controls (switches, chips,
    /// buttons) on a dark card. Every change is saved and applied at once. Esc or ✕ closes the window; it is kept, so it
    /// opens at once the next time.
    /// </summary>
    class SettingsWindow : Form
    {
        // The layout is in device-independent pixels; Gfx.Sf scales it when it is drawn.
        const float CardW = 724, Pad = 28, ColW = 316, ColGap = 36, RowH = 36, SectionH = 34, SectionGap = 22;

        static readonly Color DefaultAccent = Color.FromArgb(255, 90, 200, 250);
        static readonly Color DefaultTint = Color.FromArgb(0x40, 0x10, 0x10, 0x10);
        static readonly Color Dim = Color.FromArgb(160, 255, 255, 255);

        static readonly string[] ModeKeys = { "normal", "clear", "tint", "blur", "acrylic" };
        static readonly string[] ModeTexts = { "Windows", "Clear", "Coloured", "Blur", "Acrylic" };

        /// <summary>A clickable area of the last drawing. A slider has Drag (a fraction 0..1 along its Track) and Release.</summary>
        class Hit
        {
            public RectangleF R, Track;
            public string Tag;
            public Action Click, Release;
            public Action<float> Drag;
        }

        /// <summary>One option of a row of chips.</summary>
        class Choice
        {
            public string Text, Tag;
            public bool On;
            public Action Pick;
        }

        readonly Settings s;
        readonly List<Widget> widgets;
        readonly ISettingsHost host;
        readonly List<Hit> hits = new List<Hit>();
        float bottom = 1000;                  // the lowest point of the content: the window is this tall
        Point cursor = new Point(-1, -1);     // device pixels; (-1, -1) while the mouse is not over the window
        string pressedTag;                    // the control under the button when it went down, by tag (a redraw makes new Hit objects)
        Hit dragging;

        public SettingsWindow(Settings s, List<Widget> widgets, ISettingsHost host)
        {
            this.s = s;
            this.widgets = widgets;
            this.host = host;
            Text = "FusionDesk settings";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Measure();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;   // CS_DROPSHADOW: Windows draws a shadow around the card
                return cp;
            }
        }

        Color Accent { get { return s.GetColor("accent", DefaultAccent); } }

        /// <summary>Shows the window in the middle of the screen, or brings it to the front when it is shown already.</summary>
        public void Open()
        {
            Reflow();
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
            if (!Visible) Show();
            Activate();
        }

        /// <summary>Lays the content out again, so that the height follows it (an update banner adds a row), and redraws.</summary>
        public void Reflow()
        {
            Measure();
            Invalidate();
        }

        /// <summary>Lays the content out once to find its height, then makes the window that tall.</summary>
        void Measure()
        {
            using (var bmp = new Bitmap(Gfx.S(CardW), Gfx.S(1200), PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
                DrawAll(g);
            ClientSize = new Size(Gfx.S(CardW), Gfx.S(bottom));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            using (var path = Gfx.Round(new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), Gfx.Sf(20)))
                Region = new Region(path);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // the card paints the whole window
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            DrawAll(e.Graphics);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Alt+F4 and the system close only hide the window: it is kept for the next time
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode != Keys.Escape) return;
            CloseWindow();
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var hit = HitAt(e.Location);
            if (e.Button != MouseButtons.Left || hit == null) return;
            if (hit.Drag != null)
            {
                dragging = hit;
                Capture = true;
                DragTo(hit, e.X);
            }
            else pressedTag = hit.Tag;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            cursor = e.Location;
            if (dragging != null) DragTo(dragging, e.X);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (dragging != null)
            {
                dragging.Release();
                dragging = null;
                Capture = false;
            }
            else
            {
                // the same control must be under the press and the release. The press asks for a redraw, and a redraw makes
                // new Hit objects, so the objects cannot be compared: the tags are.
                var hit = HitAt(e.Location);
                if (hit != null && hit.Tag == pressedTag && hit.Click != null) hit.Click();
            }
            pressedTag = null;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            cursor = new Point(-1, -1);
            Invalidate();
        }

        void CloseWindow()
        {
            Hide();
        }

        /// <summary>Draws the whole window into g and records the clickable areas for the mouse.</summary>
        void DrawAll(Graphics g)
        {
            hits.Clear();
            Gfx.Setup(g);
            g.Clear(Color.Transparent);
            DrawCard(g);

            Gfx.Text(g, "FusionDesk", Gfx.Semi(22), Color.White, Gfx.Sf(Pad), Gfx.Sf(16));
            Gfx.Text(g, "Settings  ·  version " + AppInfo.Version, Gfx.F(12, FontStyle.Regular), Dim, Gfx.Sf(Pad), Gfx.Sf(48));
            var close = R(CardW - Pad - 28, 20, 28, 28);
            if (Hovered(close)) Gfx.FillRound(g, close, Gfx.Sf(8), Color.FromArgb(40, 255, 255, 255));
            Gfx.TextIn(g, ((char)0xE8BB).ToString(), Gfx.Icon(11), Color.White, close, StringAlignment.Center, StringAlignment.Center);
            AddHit(close, "close", CloseWindow);

            float top = 96;
            string update = host.UpdateTag;
            if (update != null)
            {
                var banner = R(Pad, 84, CardW - 2 * Pad, 34);
                Gfx.FillRound(g, banner, Gfx.Sf(10), Gfx.A(Accent, Hovered(banner) ? 0.95f : 0.75f));
                Gfx.TextIn(g, "Update available: " + update + "   ·   open the download page", Gfx.F(12, FontStyle.Bold),
                    Color.White, banner, StringAlignment.Center, StringAlignment.Center);
                AddHit(banner, "update", delegate { host.Run("update"); });
                top = 134;
            }

            float left = Pad, right = Pad + ColW + ColGap;
            float yl = top, yr = top;

            // ---- the left column: the island and the taskbar ----
            yl = Section(g, left, yl, "Island");
            yl = SwitchRow(g, left, yl, "Dynamic Island", Flag("island.enabled", true), "island.enabled", Flip("island.enabled", true));
            yl = SwitchRow(g, left, yl, "System load in the island", Flag("island.system", true), "island.system", Flip("island.system", true));
            yl = SwitchRow(g, left, yl, "Win key opens the island's menu", Flag("island.winkey", true), "island.winkey", Flip("island.winkey", true));
            yl = InlineChips(g, left, yl, "Height (px)", IntChoices("island.height", 34, new[] { "26", "34", "42", "50" }, new[] { 26, 34, 42, 50 }), 40);
            yl = InlineChips(g, left, yl, "Top margin (px)", IntChoices("island.top", 6, new[] { "0", "6", "16", "30" }, new[] { 0, 6, 16, 30 }), 40);
            yl = InlineChips(g, left, yl, "Horizontal shift", IntChoices("island.shift", 0, new[] { "Left", "Centre", "Right" }, new[] { -200, 0, 200 }), 64);
            yl = SwitchRow(g, left, yl, "Night mode: darker, smaller", Flag("island.night", false), "island.night", Flip("island.night", false));
            yl = FlowChips(g, left, yl, "Appearance animation", AnimChoices());

            yl += SectionGap;
            yl = Section(g, left, yl, "Taskbar");
            yl = SwitchRow(g, left, yl, "Hide the Windows bottom bar", Flag("bar.hide", true), "bar.hide", Flip("bar.hide", true));
            yl = SwitchRow(g, left, yl, "Taskbar styling", Flag("taskbar.enabled", true), "taskbar.enabled", Flip("taskbar.enabled", true));
            // the styles below change only the Windows bottom bar: while that bar is hidden they change nothing on the screen
            if (Flag("bar.hide", true)) yl = Note(g, left, yl, "Bottom bar hidden: these styles have no effect.");
            yl = FlowChips(g, left, yl, "Style", ModeChoices("taskbar.mode", "clear", false));
            yl = FlowChips(g, left, yl, "When a window is maximised", ModeChoices("taskbar.maxmode", "same", true));
            Color tint = s.GetColor("taskbar.color", DefaultTint);
            yl = SwatchRow(g, left, yl, "Tint colour", tint, "taskbar.color", ChooseTint);
            yl = SliderRow(g, left, yl, "Tint opacity", (int)Math.Round(tint.A / 2.55), "taskbar.opacity", SetTintOpacity, ReleaseTintOpacity);

            // ---- the right column: the widgets, the look and the program ----
            yr = Section(g, right, yr, "Island widgets");
            foreach (var w in widgets)
            {
                var widget = w;
                yr = SwitchRow(g, right, yr, widget.Title, widget.Enabled2, "widget." + widget.Id + ".enabled", delegate { ToggleWidget(widget); });
            }
            // the island's idle state (see Island): shrinks to a dot after 20 s without pointer or playback
            yr = SwitchRow(g, right, yr, "Shrink the island to a dot when idle", Flag("island.idledot", true), "island.idledot", Flip("island.idledot", true));

            yr += SectionGap;
            yr = Section(g, right, yr, "Look");
            yr = SwatchRow(g, right, yr, "Accent colour", Accent, "accent", ChooseAccent);

            yr += SectionGap;
            yr = Section(g, right, yr, "General");
            yr = SwitchRow(g, right, yr, "Start with Windows", host.Autostart, "autostart", delegate { host.Autostart = !host.Autostart; });
            yr = SwitchRow(g, right, yr, "Check for updates", Flag("update.check", true), "update.check", Flip("update.check", true));
            yr = ButtonRow(g, right, yr, "Settings folder", "Open", "open-folder", delegate { host.Run("open-folder"); }, false);
            yr = ButtonRow(g, right, yr, "Exit", "Exit FusionDesk", "exit", delegate { host.Run("exit"); }, true);

            float footY = Math.Max(yl, yr) + 12;
            Gfx.TextIn(g, "Changes apply at once. Press Esc to close this window.", Gfx.F(11, FontStyle.Regular), Dim,
                R(Pad, footY, CardW - 2 * Pad, 16), StringAlignment.Near, StringAlignment.Near);
            bottom = footY + 16 + 20;
        }

        void DrawCard(Graphics g)
        {
            var card = new RectangleF(0.5f, 0.5f, Gfx.Sf(CardW) - 1, Gfx.Sf(bottom) - 1);
            using (var path = Gfx.Round(card, Gfx.Sf(20)))
            {
                using (var body = new LinearGradientBrush(card, Color.FromArgb(255, 38, 38, 46), Color.FromArgb(255, 22, 22, 28), 90f))
                    g.FillPath(body, path);
                // a soft light at the top of the card that fades out towards the bottom (no hard edge)
                using (var shine = new LinearGradientBrush(card, Color.FromArgb(34, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                    g.FillPath(shine, path);
                using (var edge = new Pen(Color.FromArgb(44, 255, 255, 255), 1f)) g.DrawPath(edge, path);
            }
        }

        // ---------------- pieces ----------------

        /// <summary>A rectangle in device-independent pixels, scaled for the screen.</summary>
        static RectangleF R(float x, float y, float w, float h)
        {
            return new RectangleF(Gfx.Sf(x), Gfx.Sf(y), Gfx.Sf(w), Gfx.Sf(h));
        }

        bool Hovered(RectangleF r)
        {
            return r.Contains(cursor);
        }

        void AddHit(RectangleF r, string tag, Action act)
        {
            hits.Add(new Hit { R = r, Tag = tag, Click = act });
        }

        Hit HitAt(Point p)
        {
            for (int i = hits.Count - 1; i >= 0; i--)   // the one drawn last is on top
                if (hits[i].R.Contains(p)) return hits[i];
            return null;
        }

        bool Flag(string key, bool def)
        {
            return s.GetBool(key, def);
        }

        /// <summary>The action of a switch: it flips the setting, saves it and applies it.</summary>
        Action Flip(string key, bool def)
        {
            return delegate { s.SetBool(key, !s.GetBool(key, def)); host.Applied(key); Reflow(); };
        }

        void ToggleWidget(Widget w)
        {
            w.Enabled2 = !w.Enabled2;
            host.Applied("widget." + w.Id + ".enabled");
        }

        /// <summary>A section title in small capitals, with a thin line under it.</summary>
        float Section(Graphics g, float x, float y, string title)
        {
            Gfx.Text(g, title.ToUpperInvariant(), Gfx.Semi(11), Dim, Gfx.Sf(x), Gfx.Sf(y));
            float ly = Gfx.Sf(y + 22);
            using (var pen = new Pen(Color.FromArgb(36, 255, 255, 255), 1f)) g.DrawLine(pen, Gfx.Sf(x), ly, Gfx.Sf(x + ColW), ly);
            return y + SectionH;
        }

        /// <summary>A line of small dim text that tells something about the controls below it. Returns the next line's top.</summary>
        float Note(Graphics g, float x, float y, string text)
        {
            Gfx.TextIn(g, text, Gfx.F(11, FontStyle.Regular), Dim, R(x, y, ColW, 20), StringAlignment.Near, StringAlignment.Center);
            return y + 24;
        }

        /// <summary>A label and a switch in the island's style. A click anywhere on the row runs toggle.</summary>
        float SwitchRow(Graphics g, float x, float y, string label, bool on, string tag, Action toggle)
        {
            var row = R(x - 8, y, ColW + 16, RowH);
            if (Hovered(row)) Gfx.FillRound(g, row, Gfx.Sf(9), Color.FromArgb(16, 255, 255, 255));
            Gfx.TextIn(g, label, Gfx.F(13, FontStyle.Regular), Color.White, R(x, y, ColW - 52, RowH), StringAlignment.Near, StringAlignment.Center);
            var track = R(x + ColW - 36, y + (RowH - 20) / 2, 36, 20);
            Gfx.FillRound(g, track, Gfx.Sf(10), on ? Accent : Color.FromArgb(70, 255, 255, 255));
            float d = Gfx.Sf(16), inset = Gfx.Sf(2);
            float knobX = on ? track.Right - d - inset : track.X + inset;
            using (var knob = new SolidBrush(Color.White)) g.FillEllipse(knob, knobX, track.Y + inset, d, d);
            AddHit(row, tag, toggle);
            return y + RowH;
        }

        /// <summary>A label on the left and a row of same-width chips on the right.</summary>
        float InlineChips(Graphics g, float x, float y, string label, List<Choice> items, float chipW)
        {
            float total = items.Count * chipW + (items.Count - 1) * 4;
            Gfx.TextIn(g, label, Gfx.F(13, FontStyle.Regular), Color.White, R(x, y, ColW - total - 10, RowH), StringAlignment.Near, StringAlignment.Center);
            float cx = x + ColW - total, cy = y + (RowH - 26) / 2;
            foreach (var it in items)
            {
                DrawChip(g, R(cx, cy, chipW, 26), it);
                cx += chipW + 4;
            }
            return y + RowH;
        }

        /// <summary>A label, and under it the chips. They wrap onto the next line at the column's edge.</summary>
        float FlowChips(Graphics g, float x, float y, string label, List<Choice> items)
        {
            Gfx.Text(g, label, Gfx.F(12, FontStyle.Regular), Dim, Gfx.Sf(x), Gfx.Sf(y + 1));
            var font = Gfx.F(12, FontStyle.Regular);
            float cx = x, cy = y + 24;
            foreach (var it in items)
            {
                float w = g.MeasureString(it.Text, font).Width / Gfx.Scale + 16;
                if (cx > x && cx + w > x + ColW) { cx = x; cy += 32; }
                DrawChip(g, R(cx, cy, w, 26), it);
                cx += w + 6;
            }
            return cy + 26 + 10;
        }

        void DrawChip(Graphics g, RectangleF r, Choice it)
        {
            bool hov = Hovered(r);
            Color fill = it.On ? Color.FromArgb(hov ? 110 : 80, Accent) : Color.FromArgb(hov ? 40 : 20, 255, 255, 255);
            Gfx.FillRound(g, r, Gfx.Sf(9), fill);
            if (it.On)
                using (var p = Gfx.Round(r, Gfx.Sf(9)))
                using (var pen = new Pen(Accent, 1f)) g.DrawPath(pen, p);
            Gfx.TextIn(g, it.Text, Gfx.F(12, it.On ? FontStyle.Bold : FontStyle.Regular), it.On ? Color.White : Dim, r,
                StringAlignment.Center, StringAlignment.Center);
            AddHit(r, it.Tag, it.Pick);
        }

        List<Choice> IntChoices(string key, int def, string[] texts, int[] values)
        {
            var list = new List<Choice>();
            int current = s.GetInt(key, def);
            for (int i = 0; i < texts.Length; i++)
            {
                int value = values[i];
                list.Add(new Choice
                {
                    Text = texts[i],
                    Tag = key + "=" + value,
                    On = current == value,
                    Pick = delegate { s.SetInt(key, value); host.Applied(key); },
                });
            }
            return list;
        }

        /// <summary>The taskbar's styles. "withSame" adds "As usual", which is the choice for a maximised window.</summary>
        List<Choice> ModeChoices(string key, string def, bool withSame)
        {
            var list = new List<Choice>();
            string current = s.Get(key, def);
            if (withSame) list.Add(StringChoice(key, "same", "As usual", current));
            for (int i = 0; i < ModeKeys.Length; i++) list.Add(StringChoice(key, ModeKeys[i], ModeTexts[i], current));
            return list;
        }

        /// <summary>The size animations of the island: the default one, spring, shutter and fade.</summary>
        List<Choice> AnimChoices()
        {
            string current = s.Get("island.anim", "default");
            return new List<Choice>
            {
                StringChoice("island.anim", "default", "Default", current),
                StringChoice("island.anim", "spring", "Spring", current),
                StringChoice("island.anim", "shutter", "Shutter", current),
                StringChoice("island.anim", "fade", "Fade", current),
            };
        }

        Choice StringChoice(string key, string value, string text, string current)
        {
            return new Choice
            {
                Text = text,
                Tag = key + "=" + value,
                On = current == value,
                Pick = delegate { s.Set(key, value); host.Applied(key); },
            };
        }

        /// <summary>A label with a button on the right (for example "Reset" or "Exit FusionDesk").</summary>
        float ButtonRow(Graphics g, float x, float y, string label, string text, string tag, Action act, bool danger)
        {
            Gfx.TextIn(g, label, Gfx.F(13, FontStyle.Regular), Color.White, R(x, y, ColW - 130, RowH), StringAlignment.Near, StringAlignment.Center);
            var b = R(x + ColW - 116, y + 5, 116, 26);
            PillButton(g, b, text, danger);
            AddHit(b, tag, act);
            return y + RowH;
        }

        void PillButton(Graphics g, RectangleF r, string text, bool danger)
        {
            bool hov = Hovered(r);
            Color fill = danger ? Color.FromArgb(hov ? 70 : 34, 255, 96, 96) : Color.FromArgb(hov ? 46 : 22, 255, 255, 255);
            Color edge = danger ? Color.FromArgb(120, 255, 96, 96) : Color.FromArgb(56, 255, 255, 255);
            Gfx.FillRound(g, r, Gfx.Sf(13), fill);
            using (var p = Gfx.Round(r, Gfx.Sf(13)))
            using (var pen = new Pen(edge, 1f)) g.DrawPath(pen, p);
            Gfx.TextIn(g, text, Gfx.F(12, FontStyle.Regular), danger ? Color.FromArgb(255, 150, 150) : Color.White, r,
                StringAlignment.Center, StringAlignment.Center);
        }

        /// <summary>A label, a colour dot and a "Change…" button.</summary>
        float SwatchRow(Graphics g, float x, float y, string label, Color c, string tag, Action choose)
        {
            Gfx.TextIn(g, label, Gfx.F(13, FontStyle.Regular), Color.White, R(x, y, ColW - 150, RowH), StringAlignment.Near, StringAlignment.Center);
            var b = R(x + ColW - 116, y + 5, 116, 26);
            PillButton(g, b, "Change…", false);
            AddHit(b, tag, choose);
            var dot = R(x + ColW - 116 - 14 - 18, y + (RowH - 18) / 2, 18, 18);
            using (var fill = new SolidBrush(Color.FromArgb(255, c))) g.FillEllipse(fill, dot);
            using (var pen = new Pen(Color.FromArgb(90, 255, 255, 255), 1f)) g.DrawEllipse(pen, dot);
            return y + RowH;
        }

        /// <summary>A label, a slider and its value. Dragging calls drag with the fraction 0..1; the release saves.</summary>
        float SliderRow(Graphics g, float x, float y, string label, int percent, string tag, Action<float> drag, Action release)
        {
            Gfx.TextIn(g, label, Gfx.F(13, FontStyle.Regular), Color.White, R(x, y, ColW - 190, RowH), StringAlignment.Near, StringAlignment.Center);
            var track = R(x + ColW - 172, y + RowH / 2 - 2, 128, 4);
            float frac = Math.Max(0f, Math.Min(1f, percent / 100f));
            Gfx.FillRound(g, track, Gfx.Sf(2), Color.FromArgb(50, 255, 255, 255));
            Gfx.FillRound(g, new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * frac), track.Height), Gfx.Sf(2), Accent);
            float d = Gfx.Sf(14);
            using (var knob = new SolidBrush(Color.White))
                g.FillEllipse(knob, track.X + track.Width * frac - d / 2, track.Y + track.Height / 2 - d / 2, d, d);
            Gfx.TextIn(g, percent + " %", Gfx.F(12, FontStyle.Regular), Dim, R(x + ColW - 40, y, 40, RowH), StringAlignment.Far, StringAlignment.Center);
            hits.Add(new Hit { R = R(x + ColW - 180, y + 4, 144, RowH - 8), Track = track, Tag = tag, Drag = drag, Release = release });
            return y + RowH;
        }

        void DragTo(Hit hit, int x)
        {
            hit.Drag(Math.Max(0f, Math.Min(1f, (x - hit.Track.X) / hit.Track.Width)));
            Invalidate();
        }

        /// <summary>The opacity of the taskbar tint while the slider is dragged: the colour is kept, the file is not written yet.</summary>
        void SetTintOpacity(float frac)
        {
            var tint = s.GetColor("taskbar.color", DefaultTint);
            s.PutColor("taskbar.color", Color.FromArgb((int)Math.Round(frac * 255), tint));
        }

        void ReleaseTintOpacity()
        {
            s.Save();
            host.Applied("taskbar.color");
        }

        void ChooseTint()
        {
            var tint = s.GetColor("taskbar.color", DefaultTint);
            using (var dlg = new ColorDialog { FullOpen = true, Color = Color.FromArgb(255, tint) })
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    s.SetColor("taskbar.color", Color.FromArgb(tint.A, dlg.Color));
                    host.Applied("taskbar.color");
                }
        }

        void ChooseAccent()
        {
            using (var dlg = new ColorDialog { FullOpen = true, Color = Accent })
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    s.SetColor("accent", Color.FromArgb(255, dlg.Color));
                    host.Applied("accent");
                }
        }
    }
}
