using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;

namespace FusionDesk
{
    /// <summary>
    /// Atoll-style "Dynamic Island" at the top of the screen.
    /// Hover: media and system readout. Click: the start menu, which takes over the job of the Windows Start menu
    /// (search, Wi-Fi, Bluetooth, volume, pinned and all apps, folders, power). Right click or the gear: FusionDesk settings.
    /// </summary>
    class Island : LayeredForm
    {
        const int Collapsed = 0, Notify = 1, Expanded = 2, MenuMode = 3, TimerMode = 4;
        const int TimerW = 360, TimerH = 176;                        // logical px of the timer panel
        const int MenuW = 600, MenuH = 430;                          // logical px of the start menu
        const int Cols = 8, PinRows = 2, AllRows = 3, PerPage = Cols * AllRows;
        const int RunMax = 8, ResultRows = 7;                        // running windows, search rows
        const int ViewPinned = 0, ViewAll = 1, ViewLook = 2, ViewGallery = 3;
        const int GalleryPerPage = Gallery.PerPage;   // thumbnails on one page of the gallery

        readonly Settings S;
        readonly MediaService M;
        readonly RadioService radios = new RadioService();
        readonly Timer anim = new Timer();
        readonly int FW, FH;
        readonly CultureInfo ru = new CultureInfo("ru-RU");
        bool radiosStarted;

        float cw, ch, tw, th;
        float vw, vh;                        // the speed of the size (the spring preset)
        int mode = Collapsed;
        DateTime lastActive = DateTime.Now;   // the last time the island had something to show or the pointer was on it
        const double IdleAfterSeconds = 20;   // idle this long (and nothing playing): the island shrinks to a dot
        const int IdleDotW = 70, IdleDotH = 14;
        /// <summary>The island is the idle dot: no content is drawn in it.</summary>
        bool IdleDot { get { return mode == Collapsed && th <= Gfx.Sf(IdleDotH) + 0.5f; } }
        bool inGame, menuOpen, leaveArmed;
        int menuView = ViewPinned, menuPage;
        string galleryFor;                   // the profile whose background the gallery sets
        int galleryTab;                      // the gallery's tab: 0 = Photos, 1 = GIFs
        bool galleryGrid;                    // false: the tab's overview; true: its thumbnails (View all)
        int galleryPage;
        List<string> galleryItems = new List<string>();
        DateTime notifyUntil = DateTime.MinValue, lastRender = DateTime.MinValue, lastFsCheck = DateTime.MinValue,
                 hoverSince = DateTime.MinValue, menuLeftAt = DateTime.MinValue, runningAt = DateTime.MinValue,
                 queryChangedAt = DateTime.MinValue, lastKeyAt = DateTime.MinValue, pendingPowerAt = DateTime.MinValue;
        string lastKey;
        bool firstSnapshot = true;
        RectangleF pill;
        float contentAlpha;
        Point cursorNow;                             // the pointer, read once per step and per frame (Hovered uses it)
        Bitmap frame;                                // the window's bitmap, kept: a new one each frame is a large allocation

        // expanded panel: the flyout under the arrow beside "Show system load", and the transparency bar while it is dragged
        bool statsFlyOpen, dragTrans;
        float statsFlyA;                    // how far the flyout is open, 0..1
        DateTime flyLeftAt = DateTime.MinValue;
        bool calOpen;                       // the calendar under the date: opened by a click on the date
        float calA;                         // how far the calendar is open, 0..1

        // the widgets: their cards hang under the expanded island, opened by the row "Widgets" in its right column
        readonly List<Widget> widgets;      // the island's widgets; their switches in the settings window choose which show
        bool widgetsFlyOpen, widgetsReading;  // the cards are open; the devices are read while they are
        float widgetsFlyA;                  // how far the cards are open, 0..1
        DateTime widgetsFlyLeftAt = DateTime.MinValue;
        const int WidgetColW = 264;         // logical px of one card (one column of the cards)
        DateTime calMonth;                  // the first day of the month the calendar shows
        RectangleF dateBox;                 // the date in island coordinates, as the expanded panel last drew it
        bool? hasBattery;

        // start menu: search
        string query = "";
        bool querySelected;   // Ctrl+A: the whole query is selected; the next letter replaces it
        bool layoutRu;        // the keyboard layout of the island's thread as last seen; the language tag shows it
        int selected;
        bool fileQueryPending;
        IntPtr focusBefore = IntPtr.Zero;
        List<SearchItem> results = new List<SearchItem>();
        bool resultsValid;
        string resultsFor;
        List<SearchItem> resultsFiles;
        List<AppEntry> resultsApps;

        // start menu: power and volume
        bool powerOpen;
        string pendingPower;
        bool dragVolume;
        RectangleF sliderR;                 // volume bar, window coordinates
        volatile float volume = -1f;        // 0..1, -1 = not known yet
        volatile bool muted;

        // start menu: running programs and tray icons (the chevron)
        bool trayOpen;
        DateTime trayAt = DateTime.MinValue;
        string trayPickPath, trayPickName;   // the program whose actions are listed (right click on its row); null = none
        const int TrayVisible = 6;           // rows of the flyout shown at once; the rest scroll with the wheel
        float trayA;                         // how far the flyout is open, 0..1
        int trayScroll;                      // the first row shown
        RectangleF trayAnchorL, trayRectL;   // the chevron, and the flyout's panel (pill-local; trayRectL is empty when not drawn)

        List<AppEntry> apps = new List<AppEntry>();
        List<AppEntry> pinned = new List<AppEntry>();
        List<WinEntry> running = new List<WinEntry>();

        // clickable areas of the current frame (window coordinates), rebuilt on every Render
        class Hit { public RectangleF R; public Action Do, Alt; public bool Quiet; }   // Quiet: no press overlay (panels, dimmed rows)
        readonly List<Hit> hits = new List<Hit>();
        Hit pressed;                                 // the control under the pointer while the button is held
        float pressV, viewFade = 1f;                 // the eased press overlay; the fade-in of the app area after a change of view
        int viewKey = int.MinValue;
        string lookProfile = "normal";               // the profile the appearance page is editing
        bool dialogOpen;                             // the photo dialog has the focus: the menu stays open meanwhile

        bool wheelOpen, dragWheel, dragBright;      // the appearance page: the colour picker, and the drags of its wheel and slider
        float wheelA;                               // how far the picker is open, 0..1
        double brightHue, brightSat;                // the hue and saturation a brightness drag keeps

        // unread messages of the pinned apps: the notice in the island, and when the window titles were last read
        string noticeTitle, noticeText;
        DateTime noticeUntil = DateTime.MinValue, lastUnreadScan = DateTime.MinValue;

        // the timer and the stopwatch: a click on the time (or on the clock of the expanded island) opens them. They keep
        // running when the panel closes, and the countdown reports its end in the island.
        bool timerOpen;                                 // the panel is shown
        DateTime timerLeftAt = DateTime.MinValue;       // when the pointer left the panel: it closes 1.5 s later
        bool timerStopwatch = true;                     // the stopwatch, or the countdown
        TimeSpan swBase;                                // the stopwatch: the time before its last start
        DateTime swStart = DateTime.MinValue;           // the stopwatch: its last start, MinValue while stopped
        readonly List<TimeSpan> laps = new List<TimeSpan>();   // the last laps, newest first
        TimeSpan cdLeft, cdPreset;                      // the countdown: the time left at its last stop, and its chosen length
        DateTime cdEnd = DateTime.MinValue;             // the countdown: when it ends, MinValue while stopped
        RectangleF timeHit;                             // the time of the collapsed island (island coordinates); empty when not drawn

        // a file dragged over the island: the hint shows what a drop does
        bool dropOver;
        string dropName = "", dropExt = "";
        static readonly string[] RunnableExtensions = { ".exe", ".com", ".scr", ".bat", ".cmd", ".ps1", ".msi", ".vbs", ".js", ".jar", ".lnk", ".reg", ".hta", ".pif" };

        /// <summary>Raised by the gear button and right click: FusionDesk's own menu should open at the point.</summary>
        public event Action<Point> SettingsRequested;

        static readonly Color Dim = Color.FromArgb(150, 255, 255, 255);
        static readonly Color Red = Color.FromArgb(255, 255, 100, 90);

        /// <summary>The colours offered on the appearance page for a profile's surface.</summary>
        static readonly Color[] Swatches =
        {
            Color.FromArgb(255, 0, 0, 0), Color.FromArgb(255, 60, 60, 66), Color.FromArgb(255, 255, 255, 255),
            Color.FromArgb(255, 30, 70, 150), Color.FromArgb(255, 30, 140, 70), Color.FromArgb(255, 160, 35, 45),
            Color.FromArgb(255, 210, 120, 30), Color.FromArgb(255, 110, 60, 170), Color.FromArgb(255, 25, 135, 140),
            Color.FromArgb(255, 190, 60, 125)
        };
        static readonly Graphics Measure;

        static Island()
        {
            Measure = Graphics.FromImage(new Bitmap(1, 1));
            Gfx.Setup(Measure);
        }

        public Island(Settings s, MediaService m, List<Widget> widgets)
        {
            S = s; M = m; this.widgets = widgets;
            FW = Gfx.S(MenuW + 40); FH = Gfx.S(MenuH + 30);
            Size = new Size(FW, FH);
            TopMost = true;
            Reposition();
            cw = tw = Gfx.Sf(150); ch = th = PillH();
            ReadVolume();   // the level is known before the first wheel notch
            anim.Interval = 15;
            anim.Tick += delegate { Step(); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += delegate { Reposition(); };
            WinKey.Tapped += OnWinKeyTap;
            AllowDrop = true;   // a file dropped on the island opens in its program
            DragEnter += OnFileDragEnter;
            DragOver += OnFileDragOver;
            DragLeave += OnFileDragLeave;
            DragDrop += OnFileDrop;
        }

        // ---------------- settings ----------------

        // the accent is read many times a frame: parsed again only when the settings change
        Color accentCache;
        int accentVersion = -1;
        Color Accent
        {
            get
            {
                if (accentVersion != S.Version) { accentCache = S.GetColor("accent", Color.FromArgb(255, 90, 200, 250)); accentVersion = S.Version; }
                return accentCache;
            }
        }

        /// <summary>Show the system readouts (CPU, RAM, ...) in the island.</summary>
        public bool ShowSystem
        {
            get { return S.GetBool("island.system", true); }
            set { S.SetBool("island.system", value); lastRender = DateTime.MinValue; }
        }

        bool OnlyGames
        {
            get { return S.GetBool("island.onlygames", true); }
            set { S.SetBool("island.onlygames", value); lastRender = DateTime.MinValue; }
        }

        bool Item(string id) { return S.GetBool("island.show." + id, id == "time" || id == "cpu" || id == "ram"); }
        void Toggle(string id) { S.SetBool("island.show." + id, !Item(id)); lastRender = DateTime.MinValue; }

        bool StatsNow { get { return ShowSystem && (inGame || !OnlyGames) && Segments().Count > 0; } }

        struct Seg { public string Label, Value; public Color Color; }

        List<Seg> Segments()
        {
            var l = new List<Seg>();
            if (Item("time")) l.Add(new Seg { Label = "", Value = DateTime.Now.ToString("HH:mm"), Color = Color.White });
            if (Item("cpu")) l.Add(new Seg { Label = "CPU", Value = string.Format("{0:0}%", SysMonitor.Cpu), Color = SysMonitor.Cpu >= 85 ? Red : Accent });
            if (Item("ram")) l.Add(new Seg { Label = "RAM", Value = string.Format("{0:0}%", SysMonitor.MemPct), Color = SysMonitor.MemPct >= 85 ? Red : Accent });
            if (Item("net")) l.Add(new Seg { Label = "↓", Value = Gfx.Speed(SysMonitor.Down), Color = Accent });
            bool chg; int bat = SysMonitor.Battery(out chg);
            if (Item("bat") && bat >= 0) l.Add(new Seg { Label = "BAT", Value = bat + "%", Color = bat <= 20 && !chg ? Red : Accent });
            return l;
        }

        // ---------------- window ----------------

        /// <summary>The island's height when it is collapsed, as the tray menu sets it (34 px by default).</summary>
        float PillH() { return Gfx.Sf(S.GetInt("island.height", 34)); }

        /// <summary>The window's place: the distance from the top and the shift from the middle, both as the settings say, kept on the screen.</summary>
        void Reposition()
        {
            var b = Screen.PrimaryScreen.Bounds;
            int x = b.X + (b.Width - FW) / 2 + Gfx.S(S.GetInt("island.shift", 0));
            x = Math.Max(b.X, Math.Min(b.Right - FW, x));
            Location = new Point(x, b.Y + Gfx.S(S.GetInt("island.top", 6)));
            lastRender = DateTime.MinValue;
        }

        /// <summary>Applies the island's height, distance from the top and shift from the settings, at once.</summary>
        public void ApplyLayout()
        {
            Reposition();
            lastRender = DateTime.MinValue;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x8 /*TOPMOST*/ | 0x08000000 /*NOACTIVATE*/;
                return cp;
            }
        }

        // while the start menu is open it gets the arrows, Enter, Esc and Tab itself
        protected override bool IsInputKey(Keys keyData)
        {
            return menuOpen || base.IsInputKey(keyData);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            anim.Start();
            if (!radiosStarted) { radiosStarted = true; radios.Start(); }
            Render();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) anim.Start();
            else { anim.Stop(); if (menuOpen) CloseMenu(false); }
            UpdateWinKey();
        }

        public void SetEnabled(bool on)
        {
            if (on) { Show(); Render(); }
            else { anim.Stop(); Hide(); }
        }

        // ---------------- the Windows key ----------------

        /// <summary>A tap of the Windows key opens this menu, the next tap closes it. Off: the Start menu, as usual.</summary>
        public bool WinKeyMenu
        {
            get { return S.GetBool("island.winkey", true); }
            set { S.SetBool("island.winkey", value); UpdateWinKey(); }
        }

        /// <summary>The hook takes the Windows key only while the island is shown, the option is on and no game is in front.</summary>
        void UpdateWinKey()
        {
            WinKey.Enabled = Visible && !inGame && WinKeyMenu;
            if (WinKey.Enabled) WinKey.Start();
        }

        /// <summary>Clicking another window or pressing Alt+Tab closes a menu that had the keyboard.</summary>
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (menuOpen && !dialogOpen) CloseMenu(false);
        }

        // the hook thread only passes the tap on; the work happens on the UI thread
        void OnWinKeyTap()
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(WinKeyTapped));
        }

        void WinKeyTapped()
        {
            if (IsDisposed) return;
            if (menuOpen) CloseMenu(true);
            else if (Visible && !inGame) OpenMenu(false);
        }

        // ---------------- behaviour ----------------

        void Step()
        {
            var now = DateTime.Now;
            cursorNow = Cursor.Position;

            if ((now - lastFsCheck).TotalMilliseconds > 500)
            {
                lastFsCheck = now;
                bool g = FullscreenActive();
                if (g != inGame)
                {
                    Program.Info("GAME", (g ? "on" : "off") + ", window " + Native.ClassOf(Native.GetForegroundWindow()));
                    inGame = g; lastRender = DateTime.MinValue;
                    if (g) CloseMenu(false);
                    UpdateWinKey();
                }
                if (inGame) Native.SetWindowPos(Handle, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, 0x13);
            }
            // the language tag follows the keyboard layout, also when a shortcut switches it
            bool ru = Native.ThreadLayoutIsRussian();
            if (ru != layoutRu) { layoutRu = ru; lastRender = DateTime.MinValue; }

            // the countdown reports its end, also while the island is not drawn
            if (cdEnd != DateTime.MinValue && now >= cdEnd) { cdLeft = TimeSpan.Zero; cdEnd = DateTime.MinValue; TimerFinished(); }

            if (!Visible) return;

            var info = M.Current;
            string key = info == null ? null : info.Title + "|" + info.Artist;
            if (key != lastKey)
            {
                if (!firstSnapshot && info != null && !string.IsNullOrEmpty(info.Title)) notifyUntil = now.AddSeconds(3.5);
                lastKey = key; firstSnapshot = false;
            }

            // the unread counts of the pinned apps, read from their window titles: a rise of a count shows a notice in the island
            if (!inGame && (now - lastUnreadScan).TotalSeconds >= 2)
            {
                lastUnreadScan = now;
                foreach (var u in Unread.Scan(Pins.All()))
                {
                    noticeTitle = u.Key;
                    noticeText = "Unread" + ": " + u.Value;
                    noticeUntil = now.AddSeconds(5);
                    lastRender = DateTime.MinValue;
                }
            }

            // Windows Search is asked once the user has stopped typing for a moment
            if (menuOpen && fileQueryPending && (now - queryChangedAt).TotalMilliseconds > 250)
            {
                fileQueryPending = false;
                Search.RequestFiles(query);
            }

            var screenPill = new RectangleF(Left + pill.X, Top + pill.Y, pill.Width, pill.Height);
            screenPill.Inflate(Gfx.Sf(4), Gfx.Sf(4));
            bool over = screenPill.Contains(Cursor.Position) || (statsFlyOpen && Hovered(StatsFlyZone())) || (calOpen && Hovered(CalZone()))
                || (widgetsFlyOpen && Hovered(WidgetsFlyZone()));
            if (dragTrans) over = true;   // the transparency bar keeps the island open while it is dragged

            // the start menu closes 1.5 s after the pointer leaves the island, unless the user is typing (then it waits
            // for Esc, Enter, the Windows key or a click elsewhere). A menu opened with the Windows key starts to close
            // only once the pointer has been on the island, so it does not vanish while the pointer is elsewhere.
            if (menuOpen)
            {
                if (over) leaveArmed = true;
                if (leaveArmed)
                {
                    if (over) menuLeftAt = DateTime.MinValue;
                    else if (menuLeftAt == DateTime.MinValue) menuLeftAt = now;
                    else if ((now - menuLeftAt).TotalMilliseconds > 1500 && (now - lastKeyAt).TotalSeconds > 3) CloseMenu(true);
                }
                if (menuOpen && (now - runningAt).TotalMilliseconds > 1000) RefreshRunning();
                if (trayOpen && (now - trayAt).TotalSeconds > 3) { trayAt = now; TrayApps.Refresh(); }
            }

            // the timer panel closes 1.5 s after the pointer leaves it; the clocks keep running
            if (timerOpen && !dropOver)
            {
                if (over) timerLeftAt = DateTime.MinValue;
                else if (timerLeftAt == DateTime.MinValue) timerLeftAt = now;
                else if ((now - timerLeftAt).TotalMilliseconds > 1500) CloseTimer();
            }

            if (over) { if (hoverSince == DateTime.MinValue) hoverSince = now; }
            else hoverSince = DateTime.MinValue;
            bool dwelled = hoverSince != DateTime.MinValue && (now - hoverSince).TotalMilliseconds > 350;
            bool hover = over && (!inGame || dwelled);
            bool playingNow = info != null && info.Playing;
            if (over || playingNow || menuOpen || dropOver || timerOpen || (now < noticeUntil && !inGame)) lastActive = now;

            if (menuOpen) { mode = MenuMode; tw = Gfx.Sf(MenuW); th = Gfx.Sf(MenuH); }
            else if (dropOver) { mode = Notify; tw = Gfx.Sf(360); th = Gfx.Sf(64); }   // the drop hint has the size of a notice
            else if (timerOpen) { mode = TimerMode; tw = Gfx.Sf(TimerW); th = Gfx.Sf(TimerH); }
            else if (now < noticeUntil && !inGame) { mode = Notify; tw = Gfx.Sf(360); th = Gfx.Sf(64); }   // a notice shows even under the pointer
            else if (hover) { mode = Expanded; tw = Gfx.Sf(540); th = Gfx.Sf(190); }
            else if (now < notifyUntil) { mode = Notify; tw = Gfx.Sf(360); th = Gfx.Sf(64); }
            else if (S.GetBool("island.idledot", true) && !playingNow && !inGame && (now - lastActive).TotalSeconds > IdleAfterSeconds)
            {
                mode = Collapsed; tw = Gfx.Sf(IdleDotW); th = Gfx.Sf(IdleDotH);   // idle: a small dot, the time fades out
            }
            else
            {
                mode = Collapsed; tw = CollapsedWidth(info); th = PillH();
                if (NightNow(now)) { tw *= NightScale; th *= NightScale; }   // at night the collapsed island is a little smaller
            }

            bool flyMoving = UpdateStatsFlyout(now) | UpdateWidgetsFlyout(now) | UpdateTrayFade() | UpdateWheelFade() | UpdateCalFade();
            bool effectsMoving = UpdateEffects();
            float dw = tw - cw, dh = th - ch;
            bool animating = Math.Abs(dw) > 0.5f || Math.Abs(dh) > 0.5f || Math.Abs(vw) > 0.3f || Math.Abs(vh) > 0.3f || flyMoving || effectsMoving;
            if (animating) StepSize(AnimPreset, ref cw, ref ch, ref vw, ref vh, tw, th);
            else { cw = tw; ch = th; vw = vh = 0f; }

            double since = (now - lastRender).TotalMilliseconds;
            bool live = mode != Collapsed || (info != null && info.Playing);
            // an animated GIF behind the island moves at its own pace: the island is drawn again when its next frame is due
            bool gifDue = Look.GifFrameDue(S, Look.ProfileOf(inGame));
            if (animating || (live && since > 33) || (gifDue && since > 15) || since > 1000) Render();
        }

        float CollapsedWidth(MediaSnapshot info)
        {
            bool playing = info != null && info.Playing;
            if (!StatsNow) return Gfx.Sf(playing ? 190 : 150);
            float w = SegWidth(Segments());
            return playing ? Gfx.Sf(40) + w + Gfx.Sf(58) : Math.Max(Gfx.Sf(120), w + Gfx.Sf(36));
        }

        // ---------------- start menu: open / close ----------------

        /// <summary>Opens the menu. byClick: the pointer is on the island; otherwise the Windows key opened it.</summary>
        void OpenMenu(bool byClick)
        {
            IntPtr fg = Native.GetForegroundWindow();
            focusBefore = fg == Handle ? IntPtr.Zero : fg;
            menuOpen = true;
            leaveArmed = byClick;
            menuView = ViewPinned; menuPage = 0; viewFade = 0f;
            menuLeftAt = DateTime.MinValue;
            query = ""; querySelected = false; selected = 0; fileQueryPending = false; resultsValid = false;
            powerOpen = false; pendingPower = null; trayOpen = false; trayPickPath = null;
            apps = AppMenu.CachedApps();
            pinned = Pins.All();
            RefreshRunning();
            // the menu takes the keyboard, so typing starts a search at once; the search is typed in English
            Native.ActivateWindow(Handle);
            Native.UseEnglishLayout();
            Focus();
        }

        /// <summary>Closes the menu. The keyboard goes back to the previous window unless the user already clicked elsewhere.</summary>
        void CloseMenu(bool restoreFocus)
        {
            bool wasOpen = menuOpen;
            menuOpen = false; leaveArmed = false; dragVolume = false; powerOpen = false; trayOpen = false; trayPickPath = null;
            wheelOpen = false; dragWheel = dragBright = false;
            menuLeftAt = DateTime.MinValue;
            lastRender = DateTime.MinValue;
            if (Capture) Capture = false;
            IntPtr back = focusBefore;
            focusBefore = IntPtr.Zero;
            if (wasOpen && restoreFocus && back != IntPtr.Zero && Native.GetForegroundWindow() == Handle)
                Native.ActivateWindow(back);
        }

        void RefreshRunning()
        {
            running = AppMenu.ListRunning(Handle);
            apps = AppMenu.CachedApps();   // picks up the background-loaded list as soon as it is ready
            pinned = Pins.All();
            runningAt = DateTime.Now;
            ReadVolume();
            lastRender = DateTime.MinValue;
        }

        /// <summary>Opens or closes the chevron's flyout over the app grid. Opening it clears a search.</summary>
        void SetTray(bool open)
        {
            if (open && query.Length > 0) SetQuery("");
            trayOpen = open; trayPickPath = null; trayScroll = 0;
            if (open) { trayAt = DateTime.Now; TrayApps.Refresh(); }
            lastRender = DateTime.MinValue;
        }

        /// <summary>
        /// Eases the press overlay and the fade-in of the app area when the view changes (pinned, all apps, a page, or
        /// the search). Returns true while either moves.
        /// </summary>
        bool UpdateEffects()
        {
            // a button released outside the window never reaches OnMouseUp: do not keep it pressed
            if (pressed != null && (Control.MouseButtons & MouseButtons.Left) == 0) pressed = null;
            float pt = pressed != null ? 1f : 0f;
            bool pressMoving = Math.Abs(pt - pressV) > 0.01f;
            pressV = pressMoving ? pressV + (pt - pressV) * 0.4f : pt;

            int vk = query.Length > 0 ? -1 : menuView * 100 + menuPage;
            if (vk != viewKey) { viewKey = vk; viewFade = 0f; }
            bool viewMoving = viewFade < 1f;
            if (viewMoving) viewFade = Math.Min(1f, viewFade + 0.12f);
            return pressMoving || viewMoving;
        }

        /// <summary>A click at p is outside the open chevron flyout (and not on the chevron itself): it closes the flyout.</summary>
        bool OutsideTray(Point p)
        {
            return mode == MenuMode && trayOpen && !WinRect(trayRectL).Contains(p) && !WinRect(trayAnchorL).Contains(p);
        }

        /// <summary>Eases the chevron's flyout in and out. Returns true while it moves.</summary>
        bool UpdateTrayFade()
        {
            float target = trayOpen && menuOpen ? 1f : 0f, d = target - trayA;
            if (Math.Abs(d) > 0.02f) { trayA += d * 0.3f; return true; }
            trayA = target;
            return false;
        }

        /// <summary>Brings a program's window up (a hidden one too) and closes the menu. Nothing happens if it has no window.</summary>
        void OpenProgram(string path)
        {
            IntPtr h = AppMenu.WindowOf(path);
            if (h == IntPtr.Zero) return;
            AppMenu.ShowFromTray(h);
            CloseMenu(false);
        }

        /// <summary>Right click on a tray program: its actions are listed in place of the tray list.</summary>
        void OpenTrayActions(string path, string name)
        {
            trayPickPath = path; trayPickName = name;
            lastRender = DateTime.MinValue;
        }

        /// <summary>Back from a program's actions to the tray list; with no actions open, it closes the list.</summary>
        void TrayBack()
        {
            if (trayPickPath == null) { SetTray(false); return; }
            trayPickPath = null;
            lastRender = DateTime.MinValue;
        }

        /// <summary>Whether a click can bring up a window of the program, as the list shows it now.</summary>
        bool ProgramHasWindow(string path)
        {
            return TrayApps.Snapshot().Exists(a => SamePath(a.Path, path) && a.Live) ||
                   running.Exists(w => SamePath(w.Path, path));
        }

        /// <summary>Opens Explorer with the program's file selected.</summary>
        static void OpenFolderOf(string path)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Exception ex) { Program.Log("TRAY", ex); }
        }

        int PageCount() { return Math.Max(1, (apps.Count + PerPage - 1) / PerPage); }

        bool FullscreenActive()
        {
            var fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == Handle) return false;
            string cls = Native.ClassOf(fg);
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;
            // Windows reports a Direct3D application in exclusive fullscreen: that is a game, whatever its window looks like.
            if (Native.NotificationState() == 3) return true;
            // Otherwise a game's window is a popup that covers the screen (SDL, Unity, Source 2 and DirectX windows, with or
            // without caption bits). Ordinary apps are not games even when they cover the screen without a frame, and a
            // maximized window is never a game.
            int style = Native.GetWindowLong(fg, -16 /*GWL_STYLE*/);
            bool popup = (style & unchecked((int)0x80000000)) != 0;
            if (!popup || Native.IsZoomed(fg) || IsOrdinaryWindow(cls)) return false;
            Native.RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            var sb = Screen.FromHandle(fg).Bounds;
            if (!sb.Equals(Screen.FromHandle(Handle).Bounds)) return false;
            return r.Left <= sb.Left && r.Top <= sb.Top && r.Right >= sb.Right && r.Bottom >= sb.Bottom;
        }

        /// <summary>
        /// The window classes of ordinary programs: browsers and Electron apps, WinForms and Store apps, Explorer and the
        /// console. A window of these is not a game, even when it covers the whole screen.
        /// </summary>
        static bool IsOrdinaryWindow(string cls)
        {
            return cls.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) || cls.StartsWith("MozillaWindowClass", StringComparison.Ordinal) ||
                   cls.StartsWith("WindowsForms10.", StringComparison.Ordinal) || cls.StartsWith("XamlExplorerHost", StringComparison.Ordinal) ||
                   cls == "ApplicationFrameWindow" ||
                   cls == "Windows.UI.Core.CoreWindow" || cls == "CabinetWClass" || cls == "ConsoleWindowClass" ||
                   cls == "CASCADIA_HOSTING_WINDOW_CLASS" || cls == "Notepad";
        }

        // ---------------- the timer and the stopwatch ----------------

        /// <summary>The stopwatch's time now: the time before its last start, plus the time since it while it runs.</summary>
        TimeSpan StopwatchNow(DateTime now)
        {
            return swStart == DateTime.MinValue ? swBase : swBase + (now - swStart);
        }

        /// <summary>The countdown's time left now: the time at its last stop, or what is left of a running countdown.</summary>
        TimeSpan CountdownNow(DateTime now)
        {
            if (cdEnd == DateTime.MinValue) return cdLeft;
            TimeSpan left = cdEnd - now;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }

        /// <summary>A time as mm:ss, or h:mm:ss from an hour on; with tenths of a second when asked (the stopwatch).</summary>
        static string Clock(TimeSpan t, bool tenths)
        {
            int total = (int)t.TotalSeconds;
            string s = total >= 3600
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", total / 3600, total / 60 % 60, total % 60)
                : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", total / 60, total % 60);
            return tenths ? s + "." + (t.Milliseconds / 100) : s;
        }

        /// <summary>Opens the timer panel, from a click on the time. The clocks go on in the background when it closes.</summary>
        void OpenTimer()
        {
            timerOpen = true;
            timerLeftAt = DateTime.MinValue;
            statsFlyOpen = false;
            calOpen = false;
            lastRender = DateTime.MinValue;
        }

        void CloseTimer()
        {
            timerOpen = false;
            timerLeftAt = DateTime.MinValue;
            lastRender = DateTime.MinValue;
        }

        /// <summary>Switches the panel between the stopwatch and the countdown; neither one stops.</summary>
        void SetTimerKind(bool stopwatch)
        {
            timerStopwatch = stopwatch;
            lastRender = DateTime.MinValue;
        }

        /// <summary>Starts or pauses the stopwatch, or the countdown.</summary>
        void ToggleTimerRun()
        {
            DateTime now = DateTime.Now;
            if (timerStopwatch)
            {
                if (swStart == DateTime.MinValue) swStart = now;
                else { swBase = StopwatchNow(now); swStart = DateTime.MinValue; }
            }
            else if (cdEnd == DateTime.MinValue)
            {
                if (cdLeft > TimeSpan.Zero) cdEnd = now + cdLeft;
            }
            else
            {
                cdLeft = CountdownNow(now);
                cdEnd = DateTime.MinValue;
            }
            lastRender = DateTime.MinValue;
        }

        /// <summary>Zeroes the stopwatch and forgets its laps, or stops the countdown and puts it back to its chosen length.</summary>
        void ResetTimer()
        {
            if (timerStopwatch)
            {
                swBase = TimeSpan.Zero;
                swStart = DateTime.MinValue;
                laps.Clear();
            }
            else
            {
                cdEnd = DateTime.MinValue;
                cdLeft = cdPreset;
            }
            lastRender = DateTime.MinValue;
        }

        /// <summary>Records a lap of the running stopwatch. The last three laps are kept.</summary>
        void AddLap()
        {
            if (swStart == DateTime.MinValue) return;
            laps.Insert(0, StopwatchNow(DateTime.Now));
            if (laps.Count > 3) laps.RemoveAt(laps.Count - 1);
            lastRender = DateTime.MinValue;
        }

        /// <summary>Starts a countdown of the given length at once, and shows the countdown.</summary>
        void StartCountdown(TimeSpan length)
        {
            cdPreset = length;
            cdLeft = length;
            cdEnd = DateTime.Now + length;
            timerStopwatch = false;
            lastRender = DateTime.MinValue;
        }

        /// <summary>The countdown has run out: a notice says so, with the system sound, and the open panel shows it too.</summary>
        void TimerFinished()
        {
            Notice("Timer", "Time is up", 8);
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
        }

        /// <summary>Shows a notice in the island for the given number of seconds.</summary>
        void Notice(string title, string text, double seconds)
        {
            noticeTitle = title;
            noticeText = text;
            noticeUntil = DateTime.Now.AddSeconds(seconds);
            lastRender = DateTime.MinValue;
        }

        /// <summary>
        /// The timer panel: the stopwatch or the countdown (the chips switch them), the time in large figures, the laps or the
        /// presets, and the buttons. The close button hides the panel; the clocks keep running.
        /// </summary>
        void DrawTimer(Graphics g, float a)
        {
            float pad = Px(14), right = Px(TimerW) - pad, w = right - pad;
            DateTime now = DateTime.Now;
            bool running = timerStopwatch ? swStart != DateTime.MinValue : cdEnd != DateTime.MinValue;
            bool finished = !timerStopwatch && cdEnd == DateTime.MinValue && cdPreset > TimeSpan.Zero && cdLeft == TimeSpan.Zero;
            TimeSpan shown = timerStopwatch ? StopwatchNow(now) : CountdownNow(now);

            // the switch between the two, and the close button
            Chip(g, new RectangleF(pad, Px(12), Px(147), Px(26)), "Stopwatch", timerStopwatch, true, a, delegate { SetTimerKind(true); });
            Chip(g, new RectangleF(pad + Px(153), Px(12), Px(147), Px(26)), "Timer", !timerStopwatch, true, a, delegate { SetTimerKind(false); });
            IconButton(g, (char)0xE8BB, right - Px(26), Px(12), Px(26), a, true, delegate { CloseTimer(); });

            // the time in large figures; a countdown that has run out shows it in the accent colour
            Gfx.TextIn(g, Clock(shown, timerStopwatch), Gfx.Light(40), Gfx.A(finished ? Accent : Color.White, a),
                new RectangleF(pad, Px(44), w, Px(52)), StringAlignment.Center, StringAlignment.Center);

            // the laps of the stopwatch, or the presets of the countdown
            if (timerStopwatch)
            {
                string lapText = "";
                for (int i = 0; i < laps.Count; i++) lapText += (i > 0 ? "     " : "") + (laps.Count - i) + ". " + Clock(laps[i], true);
                Gfx.TextIn(g, lapText, Gfx.F(11, FontStyle.Regular), Gfx.A(Dim, a),
                    new RectangleF(pad, Px(102), w, Px(20)), StringAlignment.Center, StringAlignment.Center);
            }
            else
            {
                float presetW = (w - Px(18)) / 4f;
                int[] minutes = { 1, 5, 10, 25 };
                for (int i = 0; i < minutes.Length; i++)
                {
                    int m = minutes[i];
                    var r = new RectangleF(pad + i * (presetW + Px(6)), Px(102), presetW, Px(24));
                    Chip(g, r, m + " " + "min", false, true, a, delegate { StartCountdown(TimeSpan.FromMinutes(m)); });
                }
            }

            // the buttons: start or pause, the lap (stopwatch, while it runs), and reset
            float by = Px(136), bh = Px(30), bw = Px(110), sw = Px(100), gap = Px(8);
            float total = timerStopwatch ? bw + gap + sw + gap + sw : bw + gap + sw;
            float x0 = pad + (w - total) / 2f;
            Chip(g, new RectangleF(x0, by, bw, bh), running ? "Pause" : "Start", running, true, a, delegate { ToggleTimerRun(); });
            float resetX = x0 + bw + gap;
            if (timerStopwatch)
            {
                Chip(g, new RectangleF(x0 + bw + gap, by, sw, bh), "Lap", false, running, a, delegate { AddLap(); });
                resetX = x0 + bw + gap + sw + gap;
            }
            Chip(g, new RectangleF(resetX, by, sw, bh), "Reset", false, true, a, delegate { ResetTimer(); });
        }

        // ---------------- files dragged onto the island ----------------

        /// <summary>The hint while a file is dragged over the island: its name, and what a drop does with it.</summary>
        void DrawDropHint(Graphics g, float a)
        {
            float s = Gfx.Sf(44), pad = Gfx.Sf(10);
            var r = new RectangleF(pad, pad, s, s);
            Gfx.FillRound(g, r, Gfx.Sf(10), Gfx.A(Accent, a));
            string badge = dropExt.Length > 1 && dropExt.Length <= 5 ? dropExt.Substring(1).ToUpperInvariant() : "...";
            Gfx.TextIn(g, badge, Gfx.Semi(12), Gfx.A(Color.White, a), r, StringAlignment.Center, StringAlignment.Center);
            float tx = pad + s + Gfx.Sf(12), w = cw - tx - Gfx.Sf(20);
            Gfx.TextIn(g, "Open in program", Gfx.Semi(14), Gfx.A(Color.White, a),
                new RectangleF(tx, Gfx.Sf(12), w, Gfx.Sf(20)), StringAlignment.Near, StringAlignment.Near);
            Gfx.TextIn(g, dropName, Gfx.F(12, FontStyle.Regular), Gfx.A(Dim, a),
                new RectangleF(tx, Gfx.Sf(34), w, Gfx.Sf(18)), StringAlignment.Near, StringAlignment.Near);
        }

        /// <summary>The file paths a drag carries, or null when it carries no files.</summary>
        static string[] DroppedFiles(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return null;
            var files = data.GetData(DataFormats.FileDrop) as string[];
            return files != null && files.Length > 0 ? files : null;
        }

        void OnFileDragEnter(object sender, DragEventArgs e)
        {
            string[] files = DroppedFiles(e.Data);
            if (files == null) { e.Effect = DragDropEffects.None; return; }
            e.Effect = DragDropEffects.Copy;
            dropName = System.IO.Path.GetFileName(files[0].TrimEnd('\\'));
            dropExt = System.IO.Path.GetExtension(files[0]).ToLowerInvariant();
            if (files.Length > 1) dropName += " +" + (files.Length - 1);
            if (!dropOver) Program.Info("DROP", "a file is over the island: " + dropName);
            dropOver = true;
            lastRender = DateTime.MinValue;
        }

        void OnFileDragOver(object sender, DragEventArgs e)
        {
            e.Effect = DroppedFiles(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
        }

        void OnFileDragLeave(object sender, EventArgs e)
        {
            dropOver = false;
            lastRender = DateTime.MinValue;
        }

        void OnFileDrop(object sender, DragEventArgs e)
        {
            string[] files = DroppedFiles(e.Data);
            dropOver = false;
            lastRender = DateTime.MinValue;
            if (files == null) return;
            Program.Info("DROP", files.Length + " file(s) dropped on the island");
            for (int i = 0; i < files.Length && i < 5; i++) OpenDropped(files[i]);
        }

        /// <summary>
        /// Opens a dropped file in the program associated with it. Programs and scripts are not started by a drop: a click
        /// on a file is the only thing that starts them. A folder opens in Explorer.
        /// </summary>
        void OpenDropped(string path)
        {
            string name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (Array.IndexOf(RunnableExtensions, ext) >= 0)
            {
                Notice(name, "Programs are not started by a drop", 5);
                return;
            }
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                Notice(name, "Opening", 3);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Notice(name, "No program for this file", 5);
            }
            catch (Exception ex)
            {
                Program.Log("DROP", ex);
                Notice(name, "Could not open", 5);
            }
        }

        // ---------------- input ----------------

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || contentAlpha < 0.5f) return;
            if (OutsideTray(e.Location)) { SetTray(false); return; }   // a click outside the flyout closes it, and goes no further
            // a click elsewhere on the island closes the calendar; the click itself then goes on as usual
            if (calOpen && mode == Expanded && !WinRect(CalRect()).Contains(e.Location) && !WinRect(dateBox).Contains(e.Location)) SetCal(false);
            if (wheelOpen && mode == MenuMode && menuView == ViewLook)
            {
                var disc = WinRect(WheelFullRect());
                float rr = disc.Width / 2f, dx = e.X - (disc.X + rr), dy = e.Y - (disc.Y + rr);
                if (dx * dx + dy * dy <= rr * rr)   // on the wheel: pick the colour, and keep picking while the button is held
                {
                    dragWheel = true;
                    Capture = true;
                    PickWheelAt(e.Location);
                    return;
                }
                if (!WinRect(WheelBtnRect()).Contains(e.Location)) { SetWheel(false); return; }   // any other click closes the picker, and goes no further
            }
            bool onPage = mode == MenuMode && menuView == ViewLook;
            if (onPage && WinRect(BrightZonePage()).Contains(e.Location))
            {
                double v0;
                Look.ToHsv(Look.Tint(S, lookProfile), out brightHue, out brightSat, out v0);
                dragBright = true;
                Capture = true;
                SetBrightAt(e.X);
                return;
            }
            if ((onPage || mode == Expanded) && WinRect(onPage ? TransZonePage() : TransZone()).Contains(e.Location))
            {
                dragTrans = true;
                Capture = true;
                SetTransAt(e.X);
                return;
            }
            if (mode == MenuMode && menuOpen && sliderR.Contains(e.Location))
            {
                dragVolume = true;
                Capture = true;
                SetVolumeAt(e.X);
                return;
            }
            if (mode == Expanded || mode == MenuMode || mode == TimerMode)
            {
                var list = hits.ToArray();
                for (int i = list.Length - 1; i >= 0; i--)   // the one drawn last is on top
                {
                    if (!list[i].R.Contains(e.Location)) continue;
                    if (!list[i].Quiet) pressed = list[i];
                    list[i].Do(); lastRender = DateTime.MinValue; return;
                }
            }
            // a click on the time of the collapsed island opens the timer; the rest of the island opens the menu
            if (mode == Collapsed && !inGame && !menuOpen && !timeHit.IsEmpty && WinRect(timeHit).Contains(e.Location)) { OpenTimer(); return; }
            if (!inGame && !menuOpen && mode != TimerMode && pill.Contains(e.Location)) OpenMenu(true);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            // the open tray list scrolls with the wheel
            if (trayOpen && trayPickPath == null && WinRect(trayRectL).Contains(e.Location))
            {
                int most = Math.Max(0, TrayRows().Count - TrayVisible);
                trayScroll = Math.Max(0, Math.Min(most, trayScroll - e.Delta / 120));
                lastRender = DateTime.MinValue;
                return;
            }
            // over the collapsed or expanded island the wheel changes the volume, 5 % a notch; a notice does not stop it
            if (mode == MenuMode || mode == TimerMode || e.Delta == 0 || !pill.Contains(e.Location)) return;
            if (volume < 0) { ReadVolume(); return; }   // the level is not known yet: it is read first
            SetVolume(volume + 0.05f * Math.Sign(e.Delta));
            Notice("Volume", Math.Round(volume * 100) + " %", 1.5);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragVolume && e.Button == MouseButtons.Left) SetVolumeAt(e.X);
            if (dragTrans && e.Button == MouseButtons.Left) SetTransAt(e.X);
            if (dragWheel && e.Button == MouseButtons.Left) PickWheelAt(e.Location);
            if (dragBright && e.Button == MouseButtons.Left) SetBrightAt(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            pressed = null;
            if (e.Button == MouseButtons.Left && dragTrans) { dragTrans = false; Capture = false; S.Save(); lastRender = DateTime.MinValue; return; }
            if (e.Button == MouseButtons.Left && (dragWheel || dragBright)) { dragWheel = dragBright = false; Capture = false; S.Save(); lastRender = DateTime.MinValue; return; }
            if (e.Button == MouseButtons.Left && dragVolume) { dragVolume = false; Capture = false; return; }
            if (e.Button != MouseButtons.Right) return;
            // right click on an app tile pins or unpins it; anywhere else it does nothing (the gear button opens the settings)
            if (OutsideTray(e.Location)) { SetTray(false); return; }
            if (mode == MenuMode)
            {
                var list = hits.ToArray();
                for (int i = list.Length - 1; i >= 0; i--)   // the one drawn last is on top
                    if (list[i].Alt != null && list[i].R.Contains(e.Location)) { list[i].Alt(); lastRender = DateTime.MinValue; return; }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!menuOpen) return;
            switch (e.KeyCode)
            {
                case Keys.Escape:
                    if (query.Length > 0) SetQuery(""); else if (trayOpen) TrayBack(); else if (wheelOpen) SetWheel(false); else if (menuView == ViewLook) ToggleLook(); else if (menuView == ViewGallery) GalleryBack(); else CloseMenu(true);
                    break;
                case Keys.Back:
                    if (querySelected) SetQuery("");
                    else if (query.Length > 0) SetQuery(query.Substring(0, query.Length - 1));
                    break;
                case Keys.Delete:
                    if (querySelected) SetQuery("");
                    break;
                case Keys.Enter:
                    if (results.Count > 0) RunItem(results[Math.Min(selected, results.Count - 1)]);
                    break;
                case Keys.Down:
                    if (selected < results.Count - 1) selected++;
                    break;
                case Keys.Up:
                    if (selected > 0) selected--;
                    break;
                case Keys.V:
                    if (e.Control) PasteText();
                    break;
                case Keys.A:   // Ctrl+A selects the whole query
                    if (e.Control && query.Length > 0) { querySelected = true; lastRender = DateTime.MinValue; }
                    break;
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!menuOpen || e.KeyChar < ' ') return;
            string before = querySelected ? "" : query;   // a selected query is replaced by what is typed
            if (before.Length >= 80) return;
            SetQuery(before + e.KeyChar);
            e.Handled = true;
        }

        void SetQuery(string text)
        {
            DateTime now = DateTime.Now;
            query = text; querySelected = false;
            selected = 0;
            trayOpen = false; trayPickPath = null;
            fileQueryPending = true;
            queryChangedAt = now;
            lastKeyAt = now;
            lastRender = DateTime.MinValue;
        }

        void PasteText()
        {
            string t = null;
            try { if (Clipboard.ContainsText()) t = Clipboard.GetText(); } catch { }
            if (string.IsNullOrEmpty(t)) return;
            t = t.Replace("\r", " ").Replace("\n", " ").Trim();
            if (t.Length > 0) SetQuery((querySelected ? "" : query) + t);
        }

        /// <summary>Runs a search row: launches the app, opens the setting, file or web address, then closes the menu.</summary>
        void RunItem(SearchItem it)
        {
            switch (it.Kind)
            {
                case SearchItem.KindApp: AppMenu.Launch(it.Target); break;
                case SearchItem.KindSetting:
                case SearchItem.KindFile:
                case SearchItem.KindWeb: Quick.Open(it.Target); break;
                default: return;   // "searching" placeholder
            }
            CloseMenu(false);
        }

        // ---------------- pins ----------------

        bool IsPinnedPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return pinned.Exists(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
        }

        void TogglePin(string name, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            Pins.Toggle(new AppEntry { Name = name, Path = path });
            pinned = Pins.All();
            lastRender = DateTime.MinValue;
        }

        /// <summary>A running window whose app is already pinned (matched by path or by name) is not listed twice.</summary>
        bool IsPinnedWindow(WinEntry w)
        {
            if (string.IsNullOrEmpty(w.Path)) return false;
            string name = System.IO.Path.GetFileNameWithoutExtension(w.Path);
            return pinned.Exists(e => string.Equals(e.Path, w.Path, StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        void PinWindow(WinEntry w)
        {
            if (string.IsNullOrEmpty(w.Path)) return;
            TogglePin(System.IO.Path.GetFileNameWithoutExtension(w.Path), w.Path);
        }

        // ---------------- volume and radios ----------------

        /// <summary>Reads the master volume on a worker thread (Core Audio calls never block the UI).</summary>
        void ReadVolume()
        {
            if (dragVolume) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                float v; bool m;
                if (Audio.TryGet(out v, out m)) { volume = v; muted = m; }
                else volume = -1f;
            });
        }

        void SetVolumeAt(int x)
        {
            if (sliderR.Width <= Px(12)) return;
            SetVolume((x - sliderR.X - Px(6)) / (sliderR.Width - Px(12)));
        }

        void SetVolume(float v)
        {
            v = Math.Max(0f, Math.Min(1f, v));
            bool unmute = muted;
            volume = v;
            muted = false;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                if (unmute) Audio.SetMute(false);
                Audio.SetVolume(v);
            });
            lastRender = DateTime.MinValue;
        }

        void ToggleMute()
        {
            bool m = !muted;
            muted = m;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { Audio.SetMute(m); });
            lastRender = DateTime.MinValue;
        }

        // ---------------- the night and the size presets ----------------

        const float NightScale = 0.85f;                  // the collapsed island at night, in its size
        const int NightFromDefault = 22, NightToDefault = 7;

        /// <summary>The size animation: default, spring, shutter or fade (the Appearance animation chips in the settings).</summary>
        string AnimPreset { get { return S.Get("island.anim", "default"); } }

        /// <summary>Night mode (its switch in the settings): from the night hours the island is darker, and smaller when collapsed.</summary>
        bool NightNow(DateTime now)
        {
            return S.GetBool("island.night", false) &&
                InNightHours(S.GetInt("island.night.from", NightFromDefault), S.GetInt("island.night.to", NightToDefault), now.Hour);
        }

        /// <summary>Whether an hour is in the night window. The window may cross midnight: from 22 to 7 is 22, 23, 0 ... 6.</summary>
        internal static bool InNightHours(int from, int to, int hour)
        {
            if (from == to) return false;
            return from < to ? hour >= from && hour < to : hour >= from || hour < to;
        }

        /// <summary>One frame of the island's size towards the target. The preset decides how it gets there.</summary>
        internal static void StepSize(string preset, ref float w, ref float h, ref float vw, ref float vh, float tw, float th)
        {
            float dw = tw - w, dh = th - h;
            switch (preset)
            {
                case "spring":
                    // a damped spring: it overshoots by a few per cent and settles in about a fifth of a second
                    vw = vw * 0.56f + dw * 0.10f;
                    vh = vh * 0.56f + dh * 0.10f;
                    w += vw;
                    h += vh;
                    break;
                case "shutter":
                    // the height opens or closes first; the width follows once the height is nearly there
                    h += dh * 0.28f;
                    if (Math.Abs(dh) <= Gfx.Sf(3)) w += dw * 0.28f;
                    break;
                case "fade":
                    // a slow, even glide: the size and the content change gently
                    w += dw * 0.08f;
                    h += dh * 0.08f;
                    break;
                default:
                    w += dw * 0.2f;
                    h += dh * 0.2f;
                    break;
            }
        }

        /// <summary>Redraws the island at once, for example when a setting changed.</summary>
        public void Redraw() { lastRender = DateTime.MinValue; }

        // ---------------- rendering ----------------

        void Render()
        {
            lastRender = DateTime.Now;
            Present(Compose(), Location);
        }

        /// <summary>One frame of the island: the whole window bitmap, transparent outside the island.</summary>
        internal Bitmap Compose()
        {
            var info = M.Current;
            hits.Clear();
            cursorNow = Cursor.Position;
            if (frame == null) frame = new Bitmap(FW, FH, PixelFormat.Format32bppArgb);
            var bmp = frame;
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                Gfx.Setup(g);
                pill = new RectangleF((FW - cw) / 2f, 0, cw, ch);
                float radius = Math.Min(ch / 2f, Gfx.Sf(30));
                bool big = mode == Expanded || mode == MenuMode;
                string prof = Look.ProfileOf(inGame);
                float opacity = (100 - Look.Transparency(S, prof)) / 100f;
                if (inGame && !big) opacity *= 0.56f;   // the small island in a game has always been more see-through
                Look.Paint(g, pill, radius, Look.Tint(S, prof), opacity, Look.Style(S, prof), Look.Photo(S, prof), Accent);
                if (NightNow(DateTime.Now)) Gfx.FillRound(g, pill, radius, Color.FromArgb(110, 0, 0, 0));   // night: a darker island
                contentAlpha = 1f - Math.Min(1f, Math.Abs(cw - tw) / Gfx.Sf(50) + Math.Abs(ch - th) / Gfx.Sf(30));
                if (contentAlpha > 0.02f && !IdleDot)
                {
                    using (var clip = Gfx.Round(pill, radius)) g.SetClip(clip);
                    g.TranslateTransform(pill.X, pill.Y);
                    if (mode == MenuMode) DrawMenu(g, contentAlpha);
                    else if (mode == Expanded) DrawExpanded(g, info, contentAlpha);
                    else if (mode == Notify) DrawNotify(g, info, contentAlpha);
                    else if (mode == TimerMode) DrawTimer(g, contentAlpha);
                    else DrawCollapsed(g, info, contentAlpha);
                    g.ResetTransform();
                    g.ResetClip();
                }

                // the flyout hangs below the island, outside its clip
                if (statsFlyA > 0.01f)
                {
                    g.TranslateTransform(pill.X, pill.Y);
                    DrawStatsFlyout(g, statsFlyA);
                    g.ResetTransform();
                }

                // the widgets' cards hang below the island too
                if (widgetsFlyA > 0.01f)
                {
                    g.TranslateTransform(pill.X, pill.Y);
                    DrawWidgetsFlyout(g, widgetsFlyA);
                    g.ResetTransform();
                }

                // the calendar hangs below the island too; it takes clicks only while it is open on the expanded island
                if (calA > 0.01f)
                {
                    g.TranslateTransform(pill.X, pill.Y);
                    DrawCalendar(g, calA, calOpen && mode == Expanded);
                    g.ResetTransform();
                }

                // the press overlay: a dark wash over the control under the pointer, easing in and out
                if (pressed != null && pressV > 0.01f && hits.Contains(pressed))
                    Gfx.FillRound(g, pressed.R, Gfx.Sf(9), Color.FromArgb((int)(60 * pressV), 0, 0, 0));
            }
            return bmp;
        }

        void DrawCollapsed(Graphics g, MediaSnapshot info, float a)
        {
            bool stats = StatsNow;
            timeHit = RectangleF.Empty;
            if (info != null && info.Playing)
            {
                float s = Gfx.Sf(22);
                var r = new RectangleF(Gfx.Sf(8), (ch - s) / 2, s, s);
                if (info.Art != null) Gfx.Image(g, info.Art, r, Gfx.Sf(6), a); else Note(g, r, a);
                Equalizer(g, cw - Gfx.Sf(36), ch / 2, Gfx.Sf(14), true, a);
                if (stats)
                {
                    var segs = Segments();
                    var area = new RectangleF(Gfx.Sf(40), 0, cw - Gfx.Sf(98), ch);
                    DrawSegs(g, segs, area, a);
                    timeHit = TimeSegRect(segs, area);
                }
                else
                {
                    var area = new RectangleF(Gfx.Sf(38), 0, cw - Gfx.Sf(82), ch);
                    Gfx.TextIn(g, DateTime.Now.ToString("HH:mm"), Gfx.Semi(13), Gfx.A(Color.White, a), area, StringAlignment.Center, StringAlignment.Center);
                    timeHit = TimeTextRect(area, Gfx.Semi(13));
                }
            }
            else if (stats)
            {
                var segs = Segments();
                var area = new RectangleF(0, 0, cw, ch);
                DrawSegs(g, segs, area, a);
                timeHit = TimeSegRect(segs, area);
            }
            else
            {
                var area = new RectangleF(0, 0, cw, ch);
                Gfx.TextIn(g, DateTime.Now.ToString("HH:mm"), Gfx.Semi(14), Gfx.A(Color.White, a), area, StringAlignment.Center, StringAlignment.Center);
                timeHit = TimeTextRect(area, Gfx.Semi(14));
            }
        }

        /// <summary>The part of the time text that takes a click: centred in area, a little wider than the text.</summary>
        RectangleF TimeTextRect(RectangleF area, Font f)
        {
            float w = Measure.MeasureString(DateTime.Now.ToString("HH:mm"), f).Width;
            return new RectangleF(area.X + (area.Width - w) / 2 - Gfx.Sf(6), area.Y, w + Gfx.Sf(12), area.Height);
        }

        /// <summary>The part of the segments row that takes a click on the time: the time is its first segment, when it is shown.</summary>
        RectangleF TimeSegRect(List<Seg> segs, RectangleF area)
        {
            if (segs.Count == 0 || segs[0].Label.Length > 0) return RectangleF.Empty;
            float x = area.X + (area.Width - SegWidth(segs)) / 2;
            float w = Measure.MeasureString(segs[0].Value, Gfx.Semi(14)).Width;
            return new RectangleF(x - Gfx.Sf(6), area.Y, w + Gfx.Sf(12), area.Height);
        }

        /// <summary>The notice of a pinned app that got new messages: a badge with its first letter, its name and the unread count.</summary>
        void DrawNotice(Graphics g, float a)
        {
            float s = Gfx.Sf(44), pad = Gfx.Sf(10);
            var r = new RectangleF(pad, pad, s, s);
            Gfx.FillRound(g, r, Gfx.Sf(10), Gfx.A(Accent, a));
            string letter = noticeTitle.Length > 0 ? noticeTitle.Substring(0, 1).ToUpperInvariant() : "•";
            Gfx.TextIn(g, letter, Gfx.Semi(18), Gfx.A(Color.White, a), r, StringAlignment.Center, StringAlignment.Center);
            float tx = pad + s + Gfx.Sf(12), w = cw - tx - Gfx.Sf(20);
            Gfx.TextIn(g, noticeTitle, Gfx.Semi(14), Gfx.A(Color.White, a),
                new RectangleF(tx, Gfx.Sf(12), w, Gfx.Sf(20)), StringAlignment.Near, StringAlignment.Near);
            Gfx.TextIn(g, noticeText, Gfx.F(12, FontStyle.Regular), Gfx.A(Dim, a),
                new RectangleF(tx, Gfx.Sf(34), w, Gfx.Sf(18)), StringAlignment.Near, StringAlignment.Near);
        }

        void DrawNotify(Graphics g, MediaSnapshot info, float a)
        {
            if (dropOver) { DrawDropHint(g, a); return; }
            if (noticeTitle != null && DateTime.Now < noticeUntil) { DrawNotice(g, a); return; }
            if (info == null) return;
            float s = Gfx.Sf(44), pad = Gfx.Sf(10);
            var r = new RectangleF(pad, pad, s, s);
            if (info.Art != null) Gfx.Image(g, info.Art, r, Gfx.Sf(10), a); else Note(g, r, a);
            float tx = pad + s + Gfx.Sf(12), w = cw - tx - Gfx.Sf(50);
            Gfx.TextIn(g, Join(info.Title, info.Artist), Gfx.Semi(14), Gfx.A(Color.White, a),
                new RectangleF(tx, (ch - Gfx.Sf(22)) / 2, w, Gfx.Sf(22)), StringAlignment.Near, StringAlignment.Near);
            Equalizer(g, cw - Gfx.Sf(38), ch / 2, Gfx.Sf(18), info.Playing, a);
        }

        void DrawExpanded(Graphics g, MediaSnapshot info, float a)
        {
            float pad = Gfx.Sf(18), art = Gfx.Sf(84);
            float colW = ExpColW, rx = ExpColX;
            float tx = pad + art + Gfx.Sf(14), tw2 = rx - Gfx.Sf(18) - tx;
            Color white = Gfx.A(Color.White, a), dim = Gfx.A(Dim, a);

            // ---------- media (left) ----------
            var artR = new RectangleF(pad, pad, art, art);
            if (info != null && info.Art != null) Gfx.Image(g, info.Art, artR, Gfx.Sf(14), a); else Note(g, artR, a);

            string title = info != null && info.Title.Length > 0 ? info.Title : "Nothing is playing";
            string artist = info != null ? info.Artist : "Play some music or a video";
            Gfx.TextIn(g, title, Gfx.Semi(16), white, new RectangleF(tx, Gfx.Sf(20), tw2, Gfx.Sf(24)), StringAlignment.Near, StringAlignment.Near);
            Gfx.TextIn(g, artist, Gfx.F(13, FontStyle.Regular), dim, new RectangleF(tx, Gfx.Sf(45), tw2, Gfx.Sf(20)), StringAlignment.Near, StringAlignment.Near);
            if (info != null) Equalizer(g, rx - Gfx.Sf(40), Gfx.Sf(77), Gfx.Sf(12), info.Playing, a);

            float left = pad, right = rx - Gfx.Sf(18);
            if (info != null && info.DurSec > 1)
            {
                double pos = info.CurrentPos();
                Gfx.Bar(g, new RectangleF(left, Gfx.Sf(118), right - left, Gfx.Sf(4)), (float)(pos / info.DurSec), white);
                Gfx.Text(g, Gfx.Time(pos), Gfx.F(10, FontStyle.Regular), dim, left - Gfx.Sf(2), Gfx.Sf(124));
                Gfx.TextIn(g, Gfx.Time(info.DurSec), Gfx.F(10, FontStyle.Regular), dim,
                    new RectangleF(left, Gfx.Sf(124), right - left + Gfx.Sf(2), Gfx.Sf(16)), StringAlignment.Far, StringAlignment.Near);
            }
            float cx = (left + right) / 2, cy = Gfx.Sf(160);
            bool has = info != null;
            Button(g, (char)0xE892, cx - Gfx.Sf(56), cy, 18, a, has, delegate { M.Command("prev"); });
            Button(g, has && info.Playing ? (char)0xE769 : (char)0xE768, cx, cy, 24, a, has, delegate { M.Command("toggle"); });
            Button(g, (char)0xE893, cx + Gfx.Sf(56), cy, 18, a, has, delegate { M.Command("next"); });

            // ---------- settings (right) ----------
            using (var pen = new Pen(Gfx.A(Color.FromArgb(40, 255, 255, 255), a), 1f))
                g.DrawLine(pen, rx - Gfx.Sf(9), pad, rx - Gfx.Sf(9), ch - pad);

            var now = DateTime.Now;
            Gfx.Text(g, now.ToString("HH:mm"), Gfx.Light(28), white, rx - Gfx.Sf(3), Gfx.Sf(8));
            // the clock: a click opens the timer
            AddHit(new RectangleF(rx - Gfx.Sf(3), Gfx.Sf(6), Measure.MeasureString(now.ToString("HH:mm"), Gfx.Light(28)).Width + Gfx.Sf(8), Gfx.Sf(40)),
                delegate { OpenTimer(); });

            // the date: a click opens the calendar under it, and the date lights up under the pointer
            string date = now.ToString("ddd, d MMM", System.Globalization.CultureInfo.InvariantCulture);
            float dateW = g.MeasureString(date, Gfx.F(11, FontStyle.Regular)).Width;
            dateBox = new RectangleF(rx + colW - dateW - Gfx.Sf(10), Gfx.Sf(18), dateW + Gfx.Sf(20), Gfx.Sf(22));
            if (Hovered(dateBox)) Gfx.FillRound(g, dateBox, Gfx.Sf(8), Gfx.A(Color.FromArgb(30, 255, 255, 255), a));
            Gfx.TextIn(g, date, Gfx.F(11, FontStyle.Regular), dim,
                new RectangleF(rx, Gfx.Sf(20), colW, Gfx.Sf(18)), StringAlignment.Far, StringAlignment.Near);
            AddHit(dateBox, delegate { SetCal(!calOpen); });

            bool master = ShowSystem;
            SwitchRow(g, rx, Gfx.Sf(54), colW, "Show system load", Gfx.Semi(13), master, true, a, delegate { ShowSystem = !ShowSystem; });
            DrawStatsArrow(g, a, master);
            DrawTransparency(g, a);
            if (WidgetsOn().Count > 0) DrawWidgetsRow(g, a);
        }

        // expanded panel: the right column, in island coordinates (cw is the island's current width)
        static float ExpColW { get { return Gfx.Sf(226); } }
        float ExpColX { get { return cw - Gfx.Sf(18) - ExpColW; } }

        /// <summary>The row under "Show system load". Hovering it opens the flyout.</summary>
        RectangleF StatsArrowRect() { return new RectangleF(ExpColX, Gfx.Sf(80), ExpColW, Gfx.Sf(22)); }

        /// <summary>The transparency bar, under its label; dragging it sets the transparency.</summary>
        RectangleF TransBar() { return new RectangleF(ExpColX, Gfx.Sf(134), ExpColW, Gfx.Sf(6)); }

        RectangleF TransZone()
        {
            var r = TransBar();
            r.Inflate(Gfx.Sf(4), Gfx.Sf(12));
            return r;
        }

        /// <summary>The flyout under the right column: the mode and the readouts. It hangs just below the island.</summary>
        RectangleF StatsFlyRect()
        {
            int rows = (StatItems().Count + 1) / 2;
            float chipH = Gfx.Sf(26), gap = Gfx.Sf(6), pad = Gfx.Sf(10);
            float h = pad + chipH + pad + rows * chipH + (rows - 1) * gap + pad;
            return new RectangleF(ExpColX - Gfx.Sf(6), ch + Gfx.Sf(6), ExpColW + Gfx.Sf(12), h);
        }

        /// <summary>Where the pointer keeps the island open while the flyout is up: the flyout and the gap above it.</summary>
        RectangleF StatsFlyZone()
        {
            var f = StatsFlyRect();
            return RectangleF.FromLTRB(f.Left, ch - Gfx.Sf(4), f.Right, f.Bottom);
        }

        /// <summary>The readouts the flyout offers, in their order: id and label.</summary>
        List<string[]> StatItems()
        {
            var items = new List<string[]> { new[] { "time", "Time" }, new[] { "cpu", "CPU" }, new[] { "ram", "RAM" }, new[] { "net", "Network" } };
            if (HasBattery) items.Add(new[] { "bat", "Battery" });
            return items;
        }

        bool HasBattery
        {
            get
            {
                if (hasBattery == null) { bool chg; hasBattery = SysMonitor.Battery(out chg) >= 0; }
                return hasBattery.Value;
            }
        }

        /// <summary>
        /// Opens the flyout while the pointer is on the arrow or on the flyout (a short grace period lets it cross the
        /// rows in between), and fades it in and out. Returns true while it is still moving.
        /// </summary>
        bool UpdateStatsFlyout(DateTime now)
        {
            if (mode != Expanded || menuOpen || calOpen) statsFlyOpen = false;
            else if (contentAlpha > 0.5f && ShowSystem && (Hovered(StatsArrowRect()) || (statsFlyOpen && Hovered(StatsFlyZone()))))
            {
                statsFlyOpen = true; flyLeftAt = DateTime.MinValue;
            }
            else if (statsFlyOpen)
            {
                if (flyLeftAt == DateTime.MinValue) flyLeftAt = now;
                if ((now - flyLeftAt).TotalMilliseconds > 350) statsFlyOpen = false;
            }

            float target = statsFlyOpen ? 1f : 0f, d = target - statsFlyA;
            if (menuOpen) { statsFlyA = 0f; return false; }
            if (Math.Abs(d) > 0.01f) { statsFlyA += d * 0.35f; return true; }
            statsFlyA = target;
            return false;
        }

        /// <summary>The arrow row: a hover highlight and the right arrow. Off when the readouts are off.</summary>
        void DrawStatsArrow(Graphics g, float a, bool enabled)
        {
            var r = StatsArrowRect();
            if (enabled && Hovered(r)) Gfx.FillRound(g, r, Gfx.Sf(8), Gfx.A(Color.FromArgb(30, 255, 255, 255), a));
            Gfx.TextIn(g, ((char)0xE76C).ToString(), Gfx.Icon(13), Gfx.A(enabled ? Color.White : Color.FromArgb(90, 255, 255, 255), a),
                new RectangleF(r.Right - Gfx.Sf(26), r.Y, Gfx.Sf(26), r.Height), StringAlignment.Center, StringAlignment.Center);
        }

        /// <summary>The transparency of the profile in use (normal, or the game one): its label, value and bar.</summary>
        void DrawTransparency(Graphics g, float a)
        {
            string prof = Look.ProfileOf(inGame);
            int v = Look.Transparency(S, prof);
            Gfx.TextIn(g, inGame ? "Transparency in game" : "Transparency", Gfx.F(11, FontStyle.Regular), Gfx.A(Dim, a),
                new RectangleF(ExpColX, Gfx.Sf(112), ExpColW - Gfx.Sf(50), Gfx.Sf(16)), StringAlignment.Near, StringAlignment.Center);
            Gfx.TextIn(g, v + "%", Gfx.Semi(11), Gfx.A(Color.White, a),
                new RectangleF(ExpColX + ExpColW - Gfx.Sf(50), Gfx.Sf(112), Gfx.Sf(50), Gfx.Sf(16)), StringAlignment.Far, StringAlignment.Center);
            Gfx.Bar(g, TransBar(), v / (float)Look.MaxTransparency, Gfx.A(BarColour(Look.Tint(S, prof)), a));
        }

        /// <summary>The bar takes the chosen colour; a black one would not show, so the accent colour is used instead.</summary>
        Color BarColour(Color tint)
        {
            return tint.R + tint.G + tint.B < 90 ? Accent : tint;
        }

        /// <summary>Sets the transparency of the profile in use from a point on the bar. Saved when the drag ends.</summary>
        void SetTransAt(int x)
        {
            var bar = WinRect(mode == MenuMode ? TransBarPage() : TransBar());
            if (bar.Width <= 0) return;
            float t = Math.Max(0f, Math.Min(1f, (x - bar.X) / bar.Width));
            S.PutInt("look." + TransProfile() + ".transparency", (int)Math.Round(t * Look.MaxTransparency));
            lastRender = DateTime.MinValue;
        }

        /// <summary>
        /// The flyout under the arrow, drawn outside the island's clip: the mode ("In games" or "Always") and the
        /// readouts as chips in two columns. Its chips work only while it is open on the expanded island.
        /// </summary>
        void DrawStatsFlyout(Graphics g, float a)
        {
            var fly = StatsFlyRect();
            string prof = Look.ProfileOf(inGame);
            Look.Paint(g, fly, Gfx.Sf(16), Look.Tint(S, prof), (100 - Look.Transparency(S, prof)) / 100f * a,
                Look.Style(S, prof), Look.Photo(S, prof), Accent);

            bool interactive = statsFlyOpen && mode == Expanded && ShowSystem;
            float pad = Gfx.Sf(10), gap = Gfx.Sf(6), chipH = Gfx.Sf(26);
            float w = (fly.Width - 2 * pad - gap) / 2f;
            float x0 = fly.X + pad, x1 = x0 + w + gap, y = fly.Y + pad;

            Chip(g, new RectangleF(x0, y, w, chipH), "In games", OnlyGames, interactive, a, delegate { OnlyGames = true; });
            Chip(g, new RectangleF(x1, y, w, chipH), "Always", !OnlyGames, interactive, a, delegate { OnlyGames = false; });

            y += chipH + pad;
            var items = StatItems();
            for (int i = 0; i < items.Count; i++)
            {
                string id = items[i][0];
                var r = new RectangleF(i % 2 == 0 ? x0 : x1, y + (i / 2) * (chipH + gap), w, chipH);
                Chip(g, r, items[i][1], Item(id), interactive, a, delegate { Toggle(id); });
            }
        }

        // ---------------- widgets: the cards under the expanded island ----------------

        /// <summary>The widgets that are on, in their order.</summary>
        List<Widget> WidgetsOn()
        {
            var on = new List<Widget>();
            foreach (var w in widgets) if (w.Enabled2) on.Add(w);
            return on;
        }

        /// <summary>A widget's switch changed in the settings window: the island is drawn again.</summary>
        public void WidgetsChanged() { lastRender = DateTime.MinValue; }

        /// <summary>The row "Widgets" under the transparency bar. Hovering it opens the cards.</summary>
        RectangleF WidgetsRowRect() { return new RectangleF(ExpColX, Gfx.Sf(150), ExpColW, Gfx.Sf(22)); }

        /// <summary>The cards: one column for each widget that is on, centred under the island, as tall as the tallest.</summary>
        RectangleF WidgetsFlyRect()
        {
            var on = WidgetsOn();
            float h = 0;
            foreach (var w in on) h = Math.Max(h, w.ContentHeight);
            float width = Gfx.Sf(WidgetColW) * on.Count;
            return new RectangleF((cw - width) / 2f, ch + Gfx.Sf(6), width, h);
        }

        /// <summary>Where the pointer keeps the cards open: the cards and the gap above them.</summary>
        RectangleF WidgetsFlyZone()
        {
            var f = WidgetsFlyRect();
            return RectangleF.FromLTRB(f.Left, ch - Gfx.Sf(4), f.Right, f.Bottom);
        }

        /// <summary>
        /// Opens the cards while the pointer is on the row or on the cards (a short grace period lets it cross the gap), and
        /// fades them in and out. The devices are read only while the cards are open. Returns true while it is still moving.
        /// </summary>
        bool UpdateWidgetsFlyout(DateTime now)
        {
            bool any = WidgetsOn().Count > 0;
            if (mode != Expanded || menuOpen || calOpen || !any) widgetsFlyOpen = false;
            else if (contentAlpha > 0.5f && (Hovered(WidgetsRowRect()) || (widgetsFlyOpen && Hovered(WidgetsFlyZone()))))
            {
                widgetsFlyOpen = true; widgetsFlyLeftAt = DateTime.MinValue;
            }
            else if (widgetsFlyOpen)
            {
                if (widgetsFlyLeftAt == DateTime.MinValue) widgetsFlyLeftAt = now;
                if ((now - widgetsFlyLeftAt).TotalMilliseconds > 350) widgetsFlyOpen = false;
            }

            if (widgetsFlyOpen != widgetsReading)
            {
                widgetsReading = widgetsFlyOpen;
                foreach (var w in widgets)
                {
                    var battery = w as BatteryWidget;
                    if (battery != null) battery.SetReading(widgetsReading);
                }
            }

            float target = widgetsFlyOpen ? 1f : 0f, d = target - widgetsFlyA;
            if (menuOpen) { widgetsFlyA = 0f; return false; }
            if (Math.Abs(d) > 0.01f) { widgetsFlyA += d * 0.35f; return true; }
            widgetsFlyA = target;
            return false;
        }

        /// <summary>The row "Widgets" with its arrow, under the transparency bar.</summary>
        void DrawWidgetsRow(Graphics g, float a)
        {
            var r = WidgetsRowRect();
            if (Hovered(r)) Gfx.FillRound(g, r, Gfx.Sf(8), Gfx.A(Color.FromArgb(30, 255, 255, 255), a));
            Gfx.TextIn(g, "Widgets", Gfx.Semi(13), Gfx.A(Color.White, a),
                new RectangleF(r.X + Gfx.Sf(2), r.Y, r.Width - Gfx.Sf(30), r.Height), StringAlignment.Near, StringAlignment.Center);
            Gfx.TextIn(g, ((char)0xE76C).ToString(), Gfx.Icon(13), Gfx.A(Color.White, a),
                new RectangleF(r.Right - Gfx.Sf(26), r.Y, Gfx.Sf(26), r.Height), StringAlignment.Center, StringAlignment.Center);
        }

        /// <summary>The cards: the widgets that are on, one column each, drawn by the widgets themselves.</summary>
        void DrawWidgetsFlyout(Graphics g, float a)
        {
            var box = WidgetsFlyRect();
            string prof = Look.ProfileOf(inGame);
            Look.Paint(g, box, Gfx.Sf(16), Look.Tint(S, prof), (100 - Look.Transparency(S, prof)) / 100f * a,
                Look.Style(S, prof), Look.Photo(S, prof), Accent);
            if (a < 0.6f) return;   // the text comes in once the cards are mostly there
            var on = WidgetsOn();
            float colW = Gfx.Sf(WidgetColW);
            for (int i = 0; i < on.Count; i++)
            {
                var state = g.Save();
                g.TranslateTransform(box.X + i * colW, box.Y);
                on[i].PaintTo(g, colW);
                g.Restore(state);
                if (i > 0)
                {
                    using (var pen = new Pen(Gfx.A(Color.FromArgb(40, 255, 255, 255), a), 1f))
                        g.DrawLine(pen, box.X + i * colW, box.Y + Gfx.Sf(12), box.X + i * colW, box.Bottom - Gfx.Sf(12));
                }
            }
        }

        // ---------------- the calendar under the date ----------------

        // the calendar's layout, in logical px: the padding, the month row, the gap, the weekdays, the day cells
        const int CalPad = 10, CalHead = 26, CalGap = 6, CalWeek = 18, CalCell = 26;

        /// <summary>The calendar: the width and place of the readouts flyout, hanging just below the island.</summary>
        RectangleF CalRect()
        {
            return new RectangleF(ExpColX - Gfx.Sf(6), ch + Gfx.Sf(6), ExpColW + Gfx.Sf(12), CalH());
        }

        /// <summary>The height: the month row, the weekdays and six weeks, so the calendar keeps its size from month to month.</summary>
        static float CalH() { return Gfx.Sf(2 * CalPad + CalHead + CalGap + CalWeek + 6 * CalCell); }

        /// <summary>Where the pointer keeps the island open while the calendar is up: the calendar and the gap above it.</summary>
        RectangleF CalZone()
        {
            var f = CalRect();
            return RectangleF.FromLTRB(f.Left, ch - Gfx.Sf(4), f.Right, f.Bottom);
        }

        /// <summary>Opens or closes the calendar. Opening shows the current month, and puts the readouts flyout away.</summary>
        void SetCal(bool open)
        {
            if (open)
            {
                calMonth = ThisMonth();
                statsFlyOpen = false; statsFlyA = 0f;
            }
            calOpen = open;
            lastRender = DateTime.MinValue;
        }

        /// <summary>The first day of the current month.</summary>
        static DateTime ThisMonth()
        {
            var today = DateTime.Today;
            return new DateTime(today.Year, today.Month, 1);
        }

        /// <summary>
        /// Eases the calendar open and shut. It belongs to the expanded island: it closes as soon as the island collapses,
        /// and when the menu opens. Returns true while it moves.
        /// </summary>
        bool UpdateCalFade()
        {
            if (mode != Expanded || menuOpen) calOpen = false;
            if (menuOpen) { calA = 0f; return false; }
            float target = calOpen ? 1f : 0f, d = target - calA;
            if (Math.Abs(d) > 0.01f) { calA += d * 0.35f; return true; }
            calA = target;
            return false;
        }

        /// <summary>
        /// The calendar: the month with its arrows (a click on the name goes back to the current month), the weekdays from
        /// the culture's first day of the week, and the days of six weeks. The days of the neighbouring months are dimmed,
        /// and today has the accent colour behind it. The calendar takes the clicks that are not on its arrows.
        /// </summary>
        void DrawCalendar(Graphics g, float a, bool interactive)
        {
            var box = CalRect();
            string prof = Look.ProfileOf(inGame);
            Look.Paint(g, box, Gfx.Sf(16), Look.Tint(S, prof), (100 - Look.Transparency(S, prof)) / 100f * a,
                Look.Style(S, prof), Look.Photo(S, prof), Accent);
            if (interactive) AddHit(box, delegate { }).Quiet = true;   // takes the clicks that are not on an arrow

            var culture = System.Globalization.CultureInfo.InvariantCulture;
            float pad = Gfx.Sf(CalPad), headH = Gfx.Sf(CalHead), weekH = Gfx.Sf(CalWeek), cellH = Gfx.Sf(CalCell);
            float cellW = (box.Width - 2 * pad) / 7f;
            DateTime month = calMonth;

            // the month row: the arrows, and the name in the middle
            var head = new RectangleF(box.X + pad, box.Y + pad, box.Width - 2 * pad, headH);
            var prevR = new RectangleF(head.X, head.Y, headH, headH);
            var nextR = new RectangleF(head.Right - headH, head.Y, headH, headH);
            var titleR = new RectangleF(prevR.Right, head.Y, head.Width - 2 * headH, headH);
            string name = culture.DateTimeFormat.GetMonthName(month.Month);
            name = char.ToUpper(name[0], culture) + name.Substring(1) + " " + month.Year;
            Gfx.TextIn(g, name, Gfx.Semi(12), Gfx.A(Color.White, a), titleR, StringAlignment.Center, StringAlignment.Center);
            if (interactive)
            {
                if (Hovered(prevR)) Gfx.FillRound(g, prevR, Gfx.Sf(8), Gfx.A(Color.FromArgb(30, 255, 255, 255), a));
                if (Hovered(nextR)) Gfx.FillRound(g, nextR, Gfx.Sf(8), Gfx.A(Color.FromArgb(30, 255, 255, 255), a));
            }
            Gfx.TextIn(g, ((char)0xE76B).ToString(), Gfx.Icon(12), Gfx.A(Color.White, a), prevR, StringAlignment.Center, StringAlignment.Center);
            Gfx.TextIn(g, ((char)0xE76C).ToString(), Gfx.Icon(12), Gfx.A(Color.White, a), nextR, StringAlignment.Center, StringAlignment.Center);
            if (interactive)
            {
                AddHit(prevR, delegate { calMonth = calMonth.AddMonths(-1); lastRender = DateTime.MinValue; });
                AddHit(nextR, delegate { calMonth = calMonth.AddMonths(1); lastRender = DateTime.MinValue; });
                AddHit(titleR, delegate { calMonth = ThisMonth(); lastRender = DateTime.MinValue; });
            }

            // the weekdays, starting with the culture's first day of the week
            int first = (int)culture.DateTimeFormat.FirstDayOfWeek;
            float top = head.Bottom + Gfx.Sf(CalGap);
            for (int i = 0; i < 7; i++)
            {
                string day = culture.DateTimeFormat.ShortestDayNames[(first + i) % 7];
                day = char.ToUpper(day[0], culture) + day.Substring(1);
                Gfx.TextIn(g, day, Gfx.F(10, FontStyle.Regular), Gfx.A(Dim, a),
                    new RectangleF(box.X + pad + i * cellW, top, cellW, weekH), StringAlignment.Center, StringAlignment.Center);
            }

            // the days: six weeks, from the first day of the week on or before the 1st
            int offset = ((int)month.DayOfWeek - first + 7) % 7;
            DateTime start = month.AddDays(-offset), today = DateTime.Today;
            float gridTop = top + weekH;
            for (int i = 0; i < 42; i++)
            {
                DateTime d = start.AddDays(i);
                var cell = new RectangleF(box.X + pad + (i % 7) * cellW, gridTop + (i / 7) * cellH, cellW, cellH);
                if (d == today)
                {
                    float dia = Math.Min(cell.Width, cell.Height) - Gfx.Sf(4);
                    using (var b = new SolidBrush(Gfx.A(Accent, a)))
                        g.FillEllipse(b, cell.X + (cell.Width - dia) / 2f, cell.Y + (cell.Height - dia) / 2f, dia, dia);
                }
                float k = d.Month == month.Month ? a : a * 0.35f;
                Gfx.TextIn(g, d.Day.ToString(), Gfx.F(11, FontStyle.Regular), Gfx.A(Color.White, k), cell,
                    StringAlignment.Center, StringAlignment.Center);
            }
        }

        // ---------------- appearance page ----------------

        static readonly string[] StyleNames = { "Glass", "Matte", "Droplet", "Flat", "Neon" };

        /// <summary>The palette in the bottom bar: opens the appearance page, or closes it again.</summary>
        void ToggleLook()
        {
            wheelOpen = false;
            if (menuView == ViewLook) { menuView = ViewPinned; menuPage = 0; }
            else
            {
                trayOpen = false; trayPickPath = null;
                lookProfile = Look.ProfileOf(inGame);
                menuView = ViewLook;
            }
            lastRender = DateTime.MinValue;
        }

        /// <summary>The profile the transparency bar edits: the appearance page's, or the island's own.</summary>
        string TransProfile() { return mode == MenuMode ? lookProfile : Look.ProfileOf(inGame); }

        /// <summary>The transparency bar of the appearance page, and the area around it that takes a drag.</summary>
        RectangleF TransBarPage() { return new RectangleF(Px(16), Px(324), Px(568), Px(6)); }

        RectangleF TransZonePage()
        {
            var r = TransBarPage();
            r.Inflate(Px(4), Px(12));
            return r;
        }

        static bool SameRgb(Color x, Color y) { return x.R == y.R && x.G == y.G && x.B == y.B; }

        /// <summary>
        /// The appearance page: the profile the choices are for ("Normal" or "In games"), then the colour, the style, the
        /// transparency and the photo of that profile. The island and its game look are set up separately.
        /// </summary>
        void DrawLookPage(Graphics g, float a)
        {
            float pad = Px(16), right = Px(MenuW) - pad, w = right - pad;
            string p = lookProfile;
            Color dim = Gfx.A(Dim, a);
            var caption = Gfx.F(10, FontStyle.Regular);

            Gfx.TextIn(g, "APPEARANCE", caption, dim, new RectangleF(pad, Px(128), Px(200), Px(22)), StringAlignment.Near, StringAlignment.Center);
            TextButton(g, new RectangleF(right - Px(132), Px(128), Px(132), Px(22)), "‹ Back", a, true,
                delegate { menuView = ViewPinned; menuPage = 0; lastRender = DateTime.MinValue; });

            Chip(g, new RectangleF(pad, Px(158), Px(150), Px(26)), "Normal", p == "normal", true, a,
                delegate { lookProfile = "normal"; lastRender = DateTime.MinValue; });
            Chip(g, new RectangleF(pad + Px(156), Px(158), Px(150), Px(26)), "In games", p == "game", true, a,
                delegate { lookProfile = "game"; lastRender = DateTime.MinValue; });

            // colour
            Gfx.TextIn(g, "Colour", caption, dim, new RectangleF(pad, Px(196), Px(200), Px(14)), StringAlignment.Near, StringAlignment.Center);
            Color tint = Look.Tint(S, p);
            float step = (w - Px(32)) / Swatches.Length;   // the wheel button takes the slot after the last swatch
            for (int i = 0; i < Swatches.Length; i++)
            {
                Color c = Swatches[i];
                var r = new RectangleF(pad + i * step, Px(212), Px(32), Px(32));
                using (var b = new SolidBrush(Gfx.A(c, a))) g.FillEllipse(b, r);
                using (var pen = new Pen(Gfx.A(Color.FromArgb(60, 255, 255, 255), a), 1f)) g.DrawEllipse(pen, r);
                bool on = SameRgb(tint, c);
                if (on || Hovered(r))
                    using (var pen = new Pen(Gfx.A(Color.White, on ? a : a * 0.4f), Px(2)))
                        g.DrawEllipse(pen, RectangleF.Inflate(r, Px(3), Px(3)));
                AddHit(r, delegate { S.SetColor("look." + p + ".tint", Color.FromArgb(255, c.R, c.G, c.B)); lastRender = DateTime.MinValue; });
            }

            DrawWheelButton(g, tint, a);
            DrawBrightness(g, tint, a, right);

            // style
            Gfx.TextIn(g, "Style", caption, dim, new RectangleF(pad, Px(256), Px(200), Px(14)), StringAlignment.Near, StringAlignment.Center);
            string style = Look.Style(S, p);
            float sw = (w - 4 * Px(6)) / Look.Styles.Length;
            for (int i = 0; i < Look.Styles.Length; i++)
            {
                string id = Look.Styles[i];
                Chip(g, new RectangleF(pad + i * (sw + Px(6)), Px(272), sw, Px(26)), StyleNames[i], style == id, true, a,
                    delegate { S.Set("look." + p + ".style", id); lastRender = DateTime.MinValue; });
            }

            // transparency: the same bar as in the expanded panel, dragged with the mouse
            Gfx.TextIn(g, "Transparency", caption, dim, new RectangleF(pad, Px(306), Px(200), Px(14)), StringAlignment.Near, StringAlignment.Center);
            int v = Look.Transparency(S, p);
            Gfx.TextIn(g, v + "%", Gfx.Semi(11), Gfx.A(Color.White, a),
                new RectangleF(right - Px(60), Px(306), Px(60), Px(14)), StringAlignment.Far, StringAlignment.Center);
            Gfx.Bar(g, TransBarPage(), v / (float)Look.MaxTransparency, Gfx.A(BarColour(tint), a));

            // a photo behind the colour: its state, and the gallery where it is chosen
            string bgKind = Look.KindOf(S, p);
            Gfx.TextIn(g, "Background photo", Gfx.F(11, FontStyle.Regular), dim, new RectangleF(pad, Px(344), Px(100), Px(26)), StringAlignment.Near, StringAlignment.Center);
            Gfx.TextIn(g, bgKind == "gif" ? "Animated GIF" : bgKind == "photo" ? "Still photo" : "None", Gfx.F(11, FontStyle.Regular), Gfx.A(Color.White, a),
                new RectangleF(pad + Px(104), Px(344), Px(200), Px(26)), StringAlignment.Near, StringAlignment.Center);
            TextButton(g, new RectangleF(right - Px(132), Px(344), Px(132), Px(26)), "Gallery ›", a, true, delegate { OpenGallery(p); });
        }

        // ---------------- gallery: the pictures and GIFs for the backgrounds ----------------

        /// <summary>
        /// Opens the gallery for the profile that asks for it: on the GIFs tab when that profile's background is an animated GIF,
        /// else on Photos. It opens at the tab's overview.
        /// </summary>
        void OpenGallery(string p)
        {
            galleryFor = p;
            galleryGrid = false;
            galleryPage = 0;
            galleryTab = Look.KindOf(S, p) == "gif" ? 1 : 0;
            LoadGallery();
            menuView = ViewGallery;
            lastRender = DateTime.MinValue;
        }

        /// <summary>Back from the gallery: to the tab's overview from its thumbnails, else to the appearance page.</summary>
        void GalleryBack()
        {
            if (galleryGrid) galleryGrid = false;
            else menuView = ViewLook;
            lastRender = DateTime.MinValue;
        }

        /// <summary>Shows a tab of the gallery (0 = Photos, 1 = GIFs) and reads its files afresh. The view stays as it is.</summary>
        void SetGalleryTab(int tab)
        {
            galleryTab = tab;
            galleryPage = 0;
            LoadGallery();
        }

        /// <summary>The folder of the current tab, made when it is missing.</summary>
        string GalleryFolder()
        {
            string folder = Gallery.TabFolder(S, galleryTab == 1);
            try { System.IO.Directory.CreateDirectory(folder); }
            catch (Exception ex) { Program.Log("GALLERY", ex); }
            return folder;
        }

        /// <summary>Reads the files of the current tab. The thumbnails are dropped, so that changed files show as they are.</summary>
        void LoadGallery()
        {
            galleryItems = Gallery.Items(GalleryFolder(), galleryTab == 1);
            Gallery.ForgetThumbs();
            lastRender = DateTime.MinValue;
        }

        /// <summary>Removes the background of the profile that opened the gallery ("No background"), and goes back to the appearance page.</summary>
        void RemoveBackground()
        {
            Look.ClearPhoto(S, galleryFor);
            menuView = ViewLook;
            galleryGrid = false;
            Notice("Background", "Background removed.", 3);
            lastRender = DateTime.MinValue;
        }

        /// <summary>
        /// Makes a file of the gallery the background of the profile that opened it, and goes back to the appearance page. A file
        /// that cannot be a background stays in the gallery, and a notice says why.
        /// </summary>
        void PickFromGallery(string path)
        {
            try
            {
                Gallery.Apply(S, galleryFor, path);
                Notice("Background", "Background set from the gallery.", 3);
                menuView = ViewLook;
                galleryGrid = false;
            }
            catch (System.IO.InvalidDataException ex) { Notice("Background", ex.Message, 6); }
            catch (Exception ex) { Program.Log("GALLERY", ex); Notice("Background", "Could not use this picture.", 6); }
            lastRender = DateTime.MinValue;
        }

        /// <summary>
        /// Asks for pictures, or GIFs, several at once, and copies them into the current tab's folder. The dialog is owned by the
        /// island, and the menu stays open meanwhile.
        /// </summary>
        void AddToGallery()
        {
            bool gifs = galleryTab == 1;
            dialogOpen = true;
            try
            {
                using (var dlg = new OpenFileDialog
                {
                    Title = gifs ? "Add GIFs to the gallery" : "Add pictures to the gallery",
                    Filter = gifs ? "GIF|*.gif" : "Pictures|*.jpg;*.jpeg;*.png;*.bmp",
                    Multiselect = true
                })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        int added, skipped;
                        Gallery.Add(dlg.FileNames, GalleryFolder(), gifs, out added, out skipped);
                        Notice("Gallery", AddedText(added, skipped, gifs ? "GIFs" : "Photos"), 5);
                        LoadGallery();
                    }
                }
            }
            catch (Exception ex) { Program.Log("GALLERY", ex); Notice("Gallery", "Could not add these files.", 6); }
            finally { dialogOpen = false; }
            Native.ActivateWindow(Handle);
            Focus();
            lastRender = DateTime.MinValue;
        }

        /// <summary>The notice after files were added to a tab: how many went in, and how many were left out.</summary>
        static string AddedText(int added, int skipped, string tab)
        {
            string text = added > 0 ? "Added " + added + " to " + tab : "Nothing added to " + tab;
            if (skipped > 0) text += ". Left out " + skipped + " that cannot be used";
            return text + ".";
        }

        /// <summary>Opens the current tab's folder in Explorer, so that files can be put into it.</summary>
        void OpenGalleryFolder()
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "\"" + GalleryFolder() + "\""); }
            catch (Exception ex) { Program.Log("GALLERY", ex); }
        }

        /// <summary>
        /// The gallery page. Its top row has the way back, the two tabs (Photos and GIFs) and "No background". The overview of a
        /// tab shows its first four pictures, and has the buttons that add files and show them all ("View all"). The thumbnails
        /// show eight to a page; a click on one makes it the background of the profile that opened the gallery.
        /// </summary>
        void DrawGalleryPage(Graphics g, float a)
        {
            float pad = Px(16), right = Px(MenuW) - pad, rowH = Px(26);
            Color dim = Gfx.A(Dim, a);
            bool gifs = galleryTab == 1;
            string folder = Gallery.TabFolder(S, gifs);
            int pages = Math.Max(1, (galleryItems.Count + GalleryPerPage - 1) / GalleryPerPage);
            if (galleryPage >= pages) galleryPage = pages - 1;
            if (galleryPage < 0) galleryPage = 0;

            // the top row: the way back, the tabs, and no background
            float row1 = Px(128), row2 = Px(160);
            TextButton(g, new RectangleF(pad, row1, Px(120), rowH), galleryGrid ? "‹ Gallery" : "‹ Appearance", a, true,
                delegate { GalleryBack(); });
            Chip(g, new RectangleF(pad + Px(130), row1, Px(90), rowH), "Photos", !gifs, true, a, delegate { SetGalleryTab(0); });
            Chip(g, new RectangleF(pad + Px(226), row1, Px(90), rowH), "GIFs", gifs, true, a, delegate { SetGalleryTab(1); });
            TextButton(g, new RectangleF(right - Px(132), row1, Px(132), rowH), "No background", a,
                Look.KindOf(S, galleryFor) != "none", delegate { RemoveBackground(); });

            // the second row: adding files and opening the folder, then "View all", or the paging of the thumbnails
            TextButton(g, new RectangleF(pad, row2, Px(120), rowH), "Add files…", a, true, delegate { AddToGallery(); });
            TextButton(g, new RectangleF(pad + Px(128), row2, Px(120), rowH), "Open folder", a, true, delegate { OpenGalleryFolder(); });
            if (galleryGrid)
            {
                float nx = right - Px(24), lx = nx - Px(44);
                IconButton(g, (char)0xE76C, nx, row2, Px(24), a, galleryPage < pages - 1, delegate { galleryPage++; lastRender = DateTime.MinValue; });
                Gfx.TextIn(g, (galleryPage + 1) + " / " + pages, Gfx.F(11, FontStyle.Regular), dim,
                    new RectangleF(lx, row2, Px(40), rowH), StringAlignment.Center, StringAlignment.Center);
                IconButton(g, (char)0xE76B, lx - Px(24), row2, Px(24), a, galleryPage > 0, delegate { galleryPage--; lastRender = DateTime.MinValue; });
            }
            else
                TextButton(g, new RectangleF(right - Px(132), row2, Px(132), rowH), "View all ›", a, true,
                    delegate { galleryGrid = true; galleryPage = 0; lastRender = DateTime.MinValue; });

            if (!galleryGrid)
            {
                // the overview: the first four pictures of the tab, a click on one makes it the background; then the folder and
                // what the tab takes
                float thumbW = Px(128), thumbH = Px(70), thumbGap = Px(10), thumbTop = Px(200), thumbX = pad + Px(10);
                if (galleryItems.Count == 0)
                    Gfx.TextIn(g, "Nothing here yet. Add files to fill this tab.", Gfx.F(12, FontStyle.Regular), dim,
                        new RectangleF(pad, thumbTop, right - pad, thumbH), StringAlignment.Center, StringAlignment.Center);
                for (int i = 0; i < 4 && i < galleryItems.Count; i++)
                    DrawGalleryItem(g, new RectangleF(thumbX + i * (thumbW + thumbGap), thumbTop, thumbW, thumbH), galleryItems[i], a);
                Gfx.TextIn(g, folder, Gfx.F(10, FontStyle.Regular), dim, new RectangleF(pad, Px(280), right - pad, Px(16)),
                    StringAlignment.Near, StringAlignment.Center);
                Gfx.TextIn(g, gifs
                        ? "Up to 8 MB and 2048 px. Click a GIF to make it the background. View all › shows every GIF."
                        : "JPEG, PNG or BMP. Click a picture to make it the background. View all › shows every picture.",
                    Gfx.F(10, FontStyle.Regular), dim, new RectangleF(pad, Px(304), right - pad, Px(36)),
                    StringAlignment.Near, StringAlignment.Near);
                return;
            }

            // the thumbnails: four to a row, two rows to a page
            float tileW = Px(128), tileH = Px(70), gap = Px(10), gridTop = Px(200), gridX = pad + Px(10);
            if (galleryItems.Count == 0)
                Gfx.TextIn(g, "Nothing here yet. Add files, or put them into this folder yourself.", Gfx.F(12, FontStyle.Regular), dim,
                    new RectangleF(pad, gridTop, right - pad, 2 * tileH + gap), StringAlignment.Center, StringAlignment.Center);
            int start = galleryPage * GalleryPerPage;
            for (int i = 0; i < GalleryPerPage && start + i < galleryItems.Count; i++)
            {
                var r = new RectangleF(gridX + (i % 4) * (tileW + gap), gridTop + (i / 4) * (tileH + gap), tileW, tileH);
                DrawGalleryItem(g, r, galleryItems[start + i], a);
            }
            Gfx.TextIn(g, Gallery.ShortPath(folder), Gfx.F(10, FontStyle.Regular), Gfx.A(Color.FromArgb(120, 255, 255, 255), a),
                new RectangleF(pad, Px(356), right - pad, Px(16)), StringAlignment.Near, StringAlignment.Center);
        }

        /// <summary>One thumbnail of the gallery: the picture, with a mark for GIFs. A click makes it the background.</summary>
        void DrawGalleryItem(Graphics g, RectangleF r, string path, float a)
        {
            float radius = Px(8);
            bool hov = Hovered(r);
            using (var shape = Gfx.Round(r, radius))
            {
                var state = g.Save();
                g.SetClip(shape, CombineMode.Replace);
                Image img = Gallery.Thumb(path, (int)r.Width, (int)r.Height);
                if (img != null) Gallery.DrawCover(g, img, r);
                else Gfx.FillRound(g, r, radius, Gfx.A(Color.FromArgb(40, 255, 255, 255), a));
                g.Restore(state);
            }
            if (hov)
                using (var shape = Gfx.Round(r, radius))
                using (var pen = new Pen(Gfx.A(Color.White, a), Px(2)))
                    g.DrawPath(pen, shape);
            if (path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
            {
                var tag = new RectangleF(r.Right - Px(34), r.Bottom - Px(18), Px(28), Px(14));
                Gfx.FillRound(g, tag, Px(4), Gfx.A(Color.FromArgb(170, 0, 0, 0), a));
                Gfx.TextIn(g, "GIF", Gfx.F(8, FontStyle.Bold), Gfx.A(Color.White, a), tag, StringAlignment.Center, StringAlignment.Center);
            }
            AddHit(r, delegate { PickFromGallery(path); });
        }

        // ---------------- appearance page: the colour wheel and the brightness ----------------

        /// <summary>The colour wheel button: the slot after the last swatch, at the right end of the row.</summary>
        RectangleF WheelBtnRect()
        {
            float pad = Px(16), right = Px(MenuW) - pad, w = right - pad;
            float step = (w - Px(32)) / Swatches.Length;
            return new RectangleF(pad + Swatches.Length * step, Px(212), Px(32), Px(32));
        }

        /// <summary>The wheel when the picker is open: a big one, in the middle of the page.</summary>
        static RectangleF WheelFullRect()
        {
            float side = Px(200);
            return new RectangleF(Px(MenuW) / 2f - side / 2f, Px(164), side, side);
        }

        /// <summary>The brightness slider, on the line of the "Colour" caption.</summary>
        static RectangleF BrightBarPage() { return new RectangleF(Px(360), Px(199), Px(168), Px(6)); }

        /// <summary>The slider and the space around it that takes a drag.</summary>
        RectangleF BrightZonePage()
        {
            var r = BrightBarPage();
            r.Inflate(Px(6), Px(10));
            return r;
        }

        /// <summary>The wheel bitmap scaled into r, at the alpha given.</summary>
        static void DrawWheelImage(Graphics g, RectangleF r, float alpha)
        {
            var img = Look.Wheel();
            var m = new ColorMatrix();
            m.Matrix33 = Math.Max(0f, Math.Min(1f, alpha));
            using (var attr = new ImageAttributes())
            {
                attr.SetColorMatrix(m);
                var prev = g.InterpolationMode;
                var state = g.Save();   // scaled by a transform, so a fractional size (while the picker grows) stays smooth
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TranslateTransform(r.X, r.Y);
                g.ScaleTransform(r.Width / img.Width, r.Height / img.Height);
                g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attr);
                g.Restore(state);
                g.InterpolationMode = prev;
            }
        }

        /// <summary>
        /// The colour wheel button after the swatches: the wheel, a dot in its middle with the colour in use, and a ring
        /// when that colour is not one of the swatches. A click opens or closes the picker.
        /// </summary>
        void DrawWheelButton(Graphics g, Color tint, float a)
        {
            var r = WheelBtnRect();
            DrawWheelImage(g, r, a);
            float d = r.Width * 0.42f;
            var dot = new RectangleF(r.X + (r.Width - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
            using (var b = new SolidBrush(Gfx.A(tint, a))) g.FillEllipse(b, dot);
            using (var pen = new Pen(Gfx.A(Color.FromArgb(170, 255, 255, 255), a), 1f)) g.DrawEllipse(pen, dot);
            bool custom = true;
            foreach (var c in Swatches) if (SameRgb(c, tint)) custom = false;
            if (custom || Hovered(r))
                using (var pen = new Pen(Gfx.A(Color.White, custom ? a : a * 0.4f), Px(2)))
                    g.DrawEllipse(pen, RectangleF.Inflate(r, Px(3), Px(3)));
            AddHit(r, delegate { SetWheel(!wheelOpen); });
        }

        /// <summary>
        /// The brightness slider: the colour from a little above black up to its full brightness, and a knob at the colour
        /// in use. Only the brightness moves; the hue and saturation stay.
        /// </summary>
        void DrawBrightness(Graphics g, Color tint, float a, float right)
        {
            double h, s, v;
            Look.ToHsv(tint, out h, out s, out v);
            Gfx.TextIn(g, "Brightness", Gfx.F(10, FontStyle.Regular), Gfx.A(Dim, a),
                new RectangleF(Px(300), Px(196), Px(56), Px(14)), StringAlignment.Near, StringAlignment.Center);
            Gfx.TextIn(g, ((int)Math.Round(v * 100)) + "%", Gfx.Semi(11), Gfx.A(Color.White, a),
                new RectangleF(right - Px(44), Px(196), Px(44), Px(14)), StringAlignment.Far, StringAlignment.Center);

            var bar = BrightBarPage();
            using (var path = Gfx.Round(bar, bar.Height / 2f))
            using (var b = new LinearGradientBrush(bar, Gfx.A(Look.FromHsv(h, s, Look.MinBright), a), Gfx.A(Look.FromHsv(h, s, 1), a), LinearGradientMode.Horizontal))
                g.FillPath(b, path);

            float frac = (float)Math.Max(0, Math.Min(1, (v - Look.MinBright) / (1 - Look.MinBright)));
            float d = Px(12);
            var knob = new RectangleF(bar.X + frac * bar.Width - d / 2f, bar.Y + bar.Height / 2f - d / 2f, d, d);
            using (var b = new SolidBrush(Gfx.A(Color.White, a))) g.FillEllipse(b, knob);
        }

        /// <summary>
        /// The colour picker: the wheel button grows into a big wheel in the middle of the page, which dims. Dragging on
        /// the wheel picks its hue and saturation; the marker shows where the colour in use is.
        /// </summary>
        void DrawWheelPicker(Graphics g, float a)
        {
            if (menuView != ViewLook || wheelA < 0.004f) return;
            float e = wheelA;
            RectangleF small = WheelBtnRect(), big = WheelFullRect();
            var r = new RectangleF(small.X + (big.X - small.X) * e, small.Y + (big.Y - small.Y) * e,
                                   small.Width + (big.Width - small.Width) * e, small.Height + (big.Height - small.Height) * e);
            using (var b = new SolidBrush(Color.FromArgb((int)(150 * e * a), 0, 0, 0)))
                g.FillRectangle(b, 0, 0, Px(MenuW), Px(MenuH));
            DrawWheelImage(g, r, a * Math.Min(1f, e * 2f));

            Color tint = Look.Tint(S, lookProfile);
            double h, s, v;
            Look.ToHsv(tint, out h, out s, out v);
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, d = r.Width * 0.3f;
            var dot = new RectangleF(cx - d / 2f, cy - d / 2f, d, d);
            using (var b = new SolidBrush(Gfx.A(tint, a))) g.FillEllipse(b, dot);
            using (var pen = new Pen(Gfx.A(Color.White, a), Px(1.5f))) g.DrawEllipse(pen, dot);

            // the marker: the hue as the angle, the saturation as the distance from the middle
            float rad = r.Width / 2f * (float)s, ang = (float)(h * Math.PI / 180);
            var mk = new RectangleF(cx + rad * (float)Math.Cos(ang) - Px(6), cy + rad * (float)Math.Sin(ang) - Px(6), Px(12), Px(12));
            using (var pen = new Pen(Gfx.A(Color.White, a), Px(2))) g.DrawEllipse(pen, mk);
        }

        /// <summary>Opens or closes the colour picker. Closing keeps the colour in use.</summary>
        void SetWheel(bool open)
        {
            wheelOpen = open;
            if (!open) dragWheel = false;
            lastRender = DateTime.MinValue;
        }

        /// <summary>Eases the colour picker open and shut. Returns true while it moves.</summary>
        bool UpdateWheelFade()
        {
            if (menuView != ViewLook) wheelOpen = false;
            float target = wheelOpen && menuOpen ? 1f : 0f, d = target - wheelA;
            if (Math.Abs(d) > 0.01f) { wheelA += d * 0.3f; return true; }
            wheelA = target;
            return false;
        }

        /// <summary>
        /// Takes the colour under a point of the big wheel: its hue and saturation, with the brightness kept (full when the
        /// colour was almost black, so that a click on the wheel always shows a colour).
        /// </summary>
        void PickWheelAt(Point p)
        {
            var disc = WinRect(WheelFullRect());
            float rr = disc.Width / 2f, dx = p.X - (disc.X + rr), dy = p.Y - (disc.Y + rr);
            double sat = Math.Min(1, Math.Sqrt(dx * dx + dy * dy) / rr);
            double hue = Math.Atan2(dy, dx) * 180 / Math.PI;
            double h0, s0, v0;
            Look.ToHsv(Look.Tint(S, lookProfile), out h0, out s0, out v0);
            S.PutColor("look." + lookProfile + ".tint", Look.FromHsv(hue, sat, v0 < 0.2 ? 1 : v0));
            lastRender = DateTime.MinValue;
        }

        /// <summary>Sets the brightness of the colour in use from a point on the slider. Saved when the drag ends.</summary>
        void SetBrightAt(int x)
        {
            var bar = WinRect(BrightBarPage());
            if (bar.Width <= 0) return;
            float t = Math.Max(0f, Math.Min(1f, (x - bar.X) / bar.Width));
            S.PutColor("look." + lookProfile + ".tint", Look.FromHsv(brightHue, brightSat, Look.MinBright + t * (1 - Look.MinBright)));
            lastRender = DateTime.MinValue;
        }

        // ---------------- start menu: drawing ----------------

        static float Px(float v) { return Gfx.Sf(v); }

        /// <summary>
        /// The start menu, top to bottom: search box; when empty, Wi-Fi / Bluetooth / volume, then pinned apps
        /// (or all apps, paged) and running windows; when typing, the search rows; always the folder and power bar.
        /// </summary>
        void DrawMenu(Graphics g, float a)
        {
            sliderR = RectangleF.Empty;
            UpdateResults();
            DrawSearchBox(g, a);
            if (query.Length > 0)
            {
                DrawResults(g, a * viewFade);
            }
            else
            {
                DrawQuickRow(g, a);
                DrawAppArea(g, a * viewFade);
            }
            DrawBottomBar(g, a);
            DrawTrayFlyout(g, a);   // over the grid and the bar
            DrawWheelPicker(g, a);   // the colour picker, over everything
        }

        void DrawSearchBox(Graphics g, float a)
        {
            var box = new RectangleF(Px(16), Px(12), Px(480), Px(42));
            Gfx.FillRound(g, box, Px(12), Gfx.A(Color.FromArgb(30, 255, 255, 255), a));
            Gfx.TextIn(g, ((char)0xE721).ToString(), Gfx.Icon(15), Gfx.A(Dim, a),
                new RectangleF(box.X + Px(10), box.Y, Px(26), box.Height), StringAlignment.Center, StringAlignment.Center);
            var text = new RectangleF(box.X + Px(42), box.Y, box.Width - Px(92), box.Height);   // the language tag takes the right end
            if (query.Length == 0)
            {
                Gfx.TextIn(g, "Search: apps, settings, files", Gfx.F(13, FontStyle.Regular), Gfx.A(Dim, a),
                    text, StringAlignment.Near, StringAlignment.Center);
            }
            else
            {
                if (querySelected)   // Ctrl+A: the whole query is highlighted; the next letter replaces it
                {
                    float selW = Math.Min(Measure.MeasureString(query, Gfx.F(14, FontStyle.Regular)).Width, text.Width);
                    Gfx.FillRound(g, new RectangleF(text.X - Px(2), box.Y + Px(9), selW + Px(4), box.Height - Px(18)),
                        Px(6), Gfx.A(Color.FromArgb(120, Accent), a));
                }
                bool caret = !querySelected && (DateTime.Now.Millisecond / 500) % 2 == 0;
                Gfx.TextIn(g, query + (caret ? "|" : ""), Gfx.F(14, FontStyle.Regular), Gfx.A(Color.White, a),
                    text, StringAlignment.Near, StringAlignment.Center);
            }
            // the input language: the tag shows it, and a click switches it (the layout shortcut does the same)
            var tag = new RectangleF(box.Right - Px(46), box.Y + Px(9), Px(40), box.Height - Px(18));
            bool onTag = Hovered(tag);
            Gfx.FillRound(g, tag, Px(8), Gfx.A(Color.FromArgb(onTag ? 70 : 40, 255, 255, 255), a));
            Gfx.TextIn(g, layoutRu ? "RU" : "EN", Gfx.F(11, FontStyle.Bold), Gfx.A(Color.White, a),
                tag, StringAlignment.Center, StringAlignment.Center);
            AddHit(tag, delegate { Native.ToggleLayout(); });
            float by = Px(15), bs = Px(36);
            IconButton(g, (char)0xE713, Px(506), by, bs, a, true,
                delegate { if (SettingsRequested != null) SettingsRequested(Cursor.Position); });
            IconButton(g, (char)0xE8BB, Px(548), by, bs, a, true, delegate { CloseMenu(true); });
        }

        /// <summary>Wi-Fi and Bluetooth tiles and the volume card.</summary>
        void DrawQuickRow(Graphics g, float a)
        {
            float y = Px(64), h = Px(56), gap = Px(8), w = Px(128);
            RadioTile(g, new RectangleF(Px(16), y, w, h), "Wi-Fi", 0xE701, radios.WifiState, "wifi", a);
            RadioTile(g, new RectangleF(Px(16) + w + gap, y, w, h), "Bluetooth", 0xE702, radios.BtState, "bt", a);
            float vx = Px(16) + 2 * (w + gap);
            DrawVolume(g, new RectangleF(vx, y, Px(584) - vx, h), a);
        }

        void RadioTile(Graphics g, RectangleF r, string label, int glyph, int state, string what, float a)
        {
            bool present = state >= 0;
            bool on = state == 1;
            bool hov = present && Hovered(r);
            Color fill = on ? Color.FromArgb(hov ? 90 : 62, Accent) : Color.FromArgb(hov ? 40 : 20, 255, 255, 255);
            Gfx.FillRound(g, r, Px(12), Gfx.A(fill, a));
            float k = present ? a : a * 0.4f;
            Gfx.TextIn(g, ((char)glyph).ToString(), Gfx.Icon(17), Gfx.A(Color.White, k),
                new RectangleF(r.X + Px(8), r.Y, Px(28), r.Height), StringAlignment.Center, StringAlignment.Center);
            Gfx.TextIn(g, label, Gfx.Semi(13), Gfx.A(Color.White, k),
                new RectangleF(r.X + Px(40), r.Y + Px(9), r.Width - Px(46), Px(18)), StringAlignment.Near, StringAlignment.Center);
            string sub = state < 0 ? "no adapter" : state == 2 ? "unavailable" : on ? "On" : "Off";
            Gfx.TextIn(g, sub, Gfx.F(11, FontStyle.Regular), Gfx.A(on ? Color.White : Dim, k),
                new RectangleF(r.X + Px(40), r.Y + Px(28), r.Width - Px(46), Px(16)), StringAlignment.Near, StringAlignment.Center);
            if (state == 0 || state == 1) AddHit(r, delegate { radios.Toggle(what); });
        }

        void DrawVolume(Graphics g, RectangleF r, float a)
        {
            Gfx.FillRound(g, r, Px(12), Gfx.A(Color.FromArgb(20, 255, 255, 255), a));
            float v = volume;
            bool known = v >= 0;
            bool mute = muted || (known && v < 0.005f);
            var ib = new RectangleF(r.X + Px(8), r.Y + Px(10), Px(36), Px(36));
            if (known && Hovered(ib)) Gfx.FillRound(g, ib, Px(9), Gfx.A(Color.FromArgb(40, 255, 255, 255), a));
            Gfx.TextIn(g, ((char)(mute ? 0xE74F : 0xE767)).ToString(), Gfx.Icon(16), Gfx.A(known ? Color.White : Dim, a),
                ib, StringAlignment.Center, StringAlignment.Center);
            if (known) AddHit(ib, ToggleMute);

            string pct = known ? Math.Round(v * 100).ToString("0") + "%" : "—";
            Gfx.TextIn(g, "Volume", Gfx.F(11, FontStyle.Regular), Gfx.A(Dim, a),
                new RectangleF(r.X + Px(52), r.Y + Px(7), r.Width - Px(110), Px(16)), StringAlignment.Near, StringAlignment.Center);
            Gfx.TextIn(g, pct, Gfx.Semi(11), Gfx.A(Color.White, a),
                new RectangleF(r.Right - Px(60), r.Y + Px(7), Px(46), Px(16)), StringAlignment.Far, StringAlignment.Center);

            var bar = new RectangleF(r.X + Px(52), r.Bottom - Px(20), r.Width - Px(66), Px(6));
            Gfx.Bar(g, bar, known && !mute ? v : 0f, Gfx.A(mute ? Dim : Accent, a));
            sliderR = WinRect(new RectangleF(bar.X - Px(6), bar.Y - Px(12), bar.Width + Px(12), bar.Height + Px(24)));
        }

        /// <summary>Pinned apps with the running windows below them, or the paged list of all apps.</summary>
        void DrawAppArea(Graphics g, float a)
        {
            if (menuView == ViewLook) { DrawLookPage(g, a); return; }
            if (menuView == ViewGallery) { DrawGalleryPage(g, a); return; }
            float pad = Px(16), gap = Px(6), tileW = (Px(MenuW) - 2 * pad - 7 * gap) / 8f, tileH = Px(62), rowH = tileH + gap;
            float top = Px(156), right = Px(MenuW) - pad;
            Color dim = Gfx.A(Dim, a);

            if (menuView == ViewPinned)
            {
                Gfx.TextIn(g, "PINNED", Gfx.F(10, FontStyle.Regular), dim,
                    new RectangleF(pad, Px(128), Px(200), Px(22)), StringAlignment.Near, StringAlignment.Center);
                TextButton(g, new RectangleF(right - Px(140), Px(128), Px(140), Px(22)), "All apps ›", a, true,
                    delegate { menuView = ViewAll; menuPage = 0; lastRender = DateTime.MinValue; });

                if (pinned.Count == 0)
                    Gfx.TextIn(g, "Open “All apps” and right-click the one you want: it will be pinned here",
                        Gfx.F(12, FontStyle.Regular), dim, new RectangleF(pad, top, right - pad, 2 * tileH + gap),
                        StringAlignment.Center, StringAlignment.Center);
                for (int i = 0; i < Math.Min(PinRows * Cols, pinned.Count); i++)
                {
                    var app = pinned[i];
                    var r = new RectangleF(pad + (i % Cols) * (tileW + gap), top + (i / Cols) * rowH, tileW, tileH);
                    Tile(g, r, app.Path, app.Name, a, delegate { AppMenu.Launch(app.Path); CloseMenu(false); },
                         delegate { TogglePin(app.Name, app.Path); }, false);
                }
                // the running row sits right under the pinned rows that are actually used
                int pinRows = pinned.Count == 0 ? PinRows : Math.Max(1, (Math.Min(PinRows * Cols, pinned.Count) + Cols - 1) / Cols);
                DrawRunning(g, a, top + pinRows * rowH + Px(12), tileW, gap);
            }
            else
            {
                int pages = PageCount();
                if (menuPage >= pages) menuPage = pages - 1;
                if (menuPage < 0) menuPage = 0;

                Gfx.TextIn(g, "ALL APPS", Gfx.F(10, FontStyle.Regular), dim,
                    new RectangleF(pad, Px(128), Px(120), Px(22)), StringAlignment.Near, StringAlignment.Center);
                Gfx.TextIn(g, "right click — pin or unpin", Gfx.F(10, FontStyle.Regular),
                    Gfx.A(Color.FromArgb(90, 255, 255, 255), a), new RectangleF(pad + Px(112), Px(128), Px(240), Px(22)),
                    StringAlignment.Near, StringAlignment.Center);
                TextButton(g, new RectangleF(right - Px(132), Px(128), Px(132), Px(22)), "‹ Pinned", a, true,
                    delegate { menuView = ViewPinned; lastRender = DateTime.MinValue; });
                float nx = right - Px(132) - Px(8) - Px(24);
                IconButton(g, (char)0xE76C, nx, Px(128), Px(24), a, menuPage < pages - 1, delegate { menuPage++; });
                float lx = nx - Px(44);
                Gfx.TextIn(g, (menuPage + 1) + " / " + pages, Gfx.F(11, FontStyle.Regular), dim,
                    new RectangleF(lx, Px(128), Px(40), Px(22)), StringAlignment.Center, StringAlignment.Center);
                IconButton(g, (char)0xE76B, lx - Px(24), Px(128), Px(24), a, menuPage > 0, delegate { menuPage--; });

                if (apps.Count == 0)
                    Gfx.TextIn(g, "there are no shortcuts in the Start menu", Gfx.F(12, FontStyle.Regular), dim,
                        new RectangleF(pad, top, Px(400), tileH), StringAlignment.Near, StringAlignment.Center);
                int start = menuPage * PerPage;
                for (int i = 0; i < PerPage && start + i < apps.Count; i++)
                {
                    var app = apps[start + i];
                    var r = new RectangleF(pad + (i % Cols) * (tileW + gap), top + (i / Cols) * rowH, tileW, tileH);
                    Tile(g, r, app.Path, app.Name, a, delegate { AppMenu.Launch(app.Path); CloseMenu(false); },
                         delegate { TogglePin(app.Name, app.Path); }, IsPinnedPath(app.Path));
                }
            }
        }

        /// <summary>Open windows whose app is not pinned, so they can be switched to in one click.</summary>
        void DrawRunning(Graphics g, float a, float y, float tileW, float gap)
        {
            float pad = Px(16);
            var runs = running.FindAll(w => !IsPinnedWindow(w));
            if (runs.Count == 0) return;
            Gfx.TextIn(g, "RUNNING", Gfx.F(10, FontStyle.Regular), Gfx.A(Dim, a),
                new RectangleF(pad, y, Px(200), Px(16)), StringAlignment.Near, StringAlignment.Center);
            float tileH = Px(56);
            for (int i = 0; i < Math.Min(RunMax, runs.Count); i++)
            {
                var w = runs[i];
                string label = string.IsNullOrEmpty(w.Path) ? w.Title : System.IO.Path.GetFileNameWithoutExtension(w.Path);
                var r = new RectangleF(pad + i * (tileW + gap), y + Px(18), tileW, tileH);
                Tile(g, r, w.Path, label, a, delegate { AppMenu.Activate(w.H); CloseMenu(false); },
                     delegate { PinWindow(w); }, false);
            }
        }

        /// <summary>
        /// The chevron's flyout: a small rounded panel above the chevron, over the app grid. It lists the programs with a
        /// tray icon and the other running programs. A click brings the program's window up (a hidden one too); a right
        /// click lists the program's actions in the same panel. Dimmed rows have no window to show.
        /// </summary>
        void DrawTrayFlyout(Graphics g, float a)
        {
            if (trayA <= 0.01f || query.Length > 0) { trayRectL = RectangleF.Empty; return; }
            float k = a * trayA;
            bool interactive = trayOpen, actions = trayPickPath != null;
            var rows = actions ? null : TrayRows();
            var items = actions ? TrayActions(trayPickPath, trayPickName) : null;

            float pad = Px(10), w = Px(290), headH = Px(34), rowH = Px(36), footH = Px(26);
            int bodyRows = actions ? items.Count : (rows.Count == 0 ? 1 : Math.Min(TrayVisible, rows.Count));
            float h = headH + bodyRows * rowH + footH + pad;
            float bottom = trayAnchorL.Y - Px(8) + (1 - trayA) * Px(10);   // rises into place as it opens
            trayRectL = new RectangleF(trayAnchorL.Right - w, bottom - h, w, h);
            var r = trayRectL;

            if (interactive)   // the panel itself: clicks on it do not reach the grid under it
            {
                var panel = AddHit(r, delegate { });
                panel.Alt = delegate { };
                panel.Quiet = true;
            }
            Gfx.FillRound(g, r, Px(14), Gfx.A(Color.FromArgb(250, 24, 26, 32), k));
            using (var p = Gfx.Round(r, Px(14)))
            using (var pen = new Pen(Gfx.A(Color.FromArgb(40, 255, 255, 255), k), 1f)) g.DrawPath(pen, p);

            float x = r.X + pad, rw = r.Width - 2 * pad, top = r.Y + Px(4), by = r.Y + headH;
            if (actions)
            {
                Gfx.TextIn(g, trayPickName, Gfx.Semi(13), Gfx.A(Color.White, k),
                    new RectangleF(x, top, rw - Px(92), headH - Px(8)), StringAlignment.Near, StringAlignment.Center);
                TextButton(g, new RectangleF(r.Right - pad - Px(84), top, Px(84), headH - Px(8)), "‹ Back", k, interactive,
                    delegate { TrayBack(); });
                for (int i = 0; i < items.Count; i++)
                {
                    var ir = new RectangleF(x, by + i * rowH, rw, rowH - Px(2));
                    bool hov = interactive && Hovered(ir);
                    if (hov) Gfx.FillRound(g, ir, Px(9), Gfx.A(Color.FromArgb(40, 255, 255, 255), k));
                    Gfx.TextIn(g, items[i].Key, Gfx.F(13, FontStyle.Regular), Gfx.A(hov ? Color.White : Color.FromArgb(215, 255, 255, 255), k),
                        new RectangleF(ir.X + Px(12), ir.Y, ir.Width - Px(24), ir.Height), StringAlignment.Near, StringAlignment.Center);
                    if (interactive) AddHit(ir, items[i].Value);
                }
            }
            else
            {
                Gfx.TextIn(g, "RUNNING PROGRAMS", Gfx.F(10, FontStyle.Regular), Gfx.A(Dim, k),
                    new RectangleF(x, top, rw, headH - Px(8)), StringAlignment.Near, StringAlignment.Center);
                if (rows.Count == 0)
                    Gfx.TextIn(g, TrayApps.Loaded ? "No programs are running" : "Looking for icons…", Gfx.F(12, FontStyle.Regular), Gfx.A(Dim, k),
                        new RectangleF(x, by, rw, rowH), StringAlignment.Center, StringAlignment.Center);
                trayScroll = Math.Max(0, Math.Min(trayScroll, rows.Count - TrayVisible));
                for (int i = 0, shown = Math.Min(TrayVisible, rows.Count - trayScroll); i < shown; i++)
                    TrayRow(g, new RectangleF(x, by + i * rowH, rw, rowH - Px(2)), rows[trayScroll + i], k, interactive);
            }

            string hint = actions ? (ProgramHasWindow(trayPickPath) ? "" : "This program has no window, so it can't be opened from here")
                        : rows.Count > TrayVisible ? "Scroll with the mouse wheel, total " + rows.Count
                        : "Click — open the window · right click — actions";
            if (hint.Length > 0)
                Gfx.TextIn(g, hint, Gfx.F(10, FontStyle.Regular), Gfx.A(Color.FromArgb(110, 255, 255, 255), k),
                    new RectangleF(x, r.Bottom - footH, rw, footH - Px(4)), StringAlignment.Near, StringAlignment.Center);
        }

        /// <summary>The tray programs, then the other running windows: one row per program, those with a window first.</summary>
        List<RunningApp> TrayRows()
        {
            var rows = new List<RunningApp>();
            foreach (var app in TrayApps.Snapshot())
            {
                var item = app;
                rows.Add(new RunningApp
                {
                    Name = item.Name, Path = item.Path, Icon = item.Icon,
                    Live = item.Live || running.Exists(w => SamePath(w.Path, item.Path))
                });
            }
            foreach (var w in running)
            {
                if (string.IsNullOrEmpty(w.Path) || rows.Exists(r => SamePath(r.Path, w.Path))) continue;
                rows.Add(new RunningApp { Name = System.IO.Path.GetFileNameWithoutExtension(w.Path), Path = w.Path, Live = true });
            }
            rows.Sort(delegate (RunningApp x, RunningApp y)
            {
                if (x.Live != y.Live) return x.Live ? -1 : 1;
                return string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return rows;
        }

        /// <summary>
        /// The actions for one program, listed in the flyout after a right click on its row. They are FusionDesk's own: the
        /// menu Windows shows for a tray icon is built by the program and cannot be opened from here.
        /// </summary>
        List<KeyValuePair<string, Action>> TrayActions(string path, string name)
        {
            var items = new List<KeyValuePair<string, Action>>();
            if (ProgramHasWindow(path))
            {
                items.Add(new KeyValuePair<string, Action>("Open window", delegate { OpenProgram(path); }));
                items.Add(new KeyValuePair<string, Action>("Close window", delegate { AppMenu.CloseWindowsOf(path); CloseMenu(false); }));
            }
            items.Add(new KeyValuePair<string, Action>(IsPinnedPath(path) ? "Unpin from the island" : "Pin to the island",
                delegate { TogglePin(name, path); }));
            items.Add(new KeyValuePair<string, Action>("Open program folder", delegate { OpenFolderOf(path); CloseMenu(false); }));
            return items;
        }

        static bool SamePath(string x, string y)
        {
            return x != null && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>One program in the flyout: its icon and name. A click opens its window; a right click lists its actions. Dimmed without a window.</summary>
        void TrayRow(Graphics g, RectangleF r, RunningApp app, float k, bool interactive)
        {
            float ka = app.Live ? k : k * 0.45f;
            bool hov = interactive && app.Live && Hovered(r);
            if (hov) Gfx.FillRound(g, r, Px(9), Gfx.A(Color.FromArgb(40, 255, 255, 255), k));
            float size = Px(22);
            var ir = new RectangleF(r.X + Px(10), r.Y + (r.Height - size) / 2, size, size);
            Bitmap bmp = GetIcon(app.Path) ?? app.Icon;   // the app's own icon, else the one Windows keeps for the tray
            if (bmp != null) Gfx.Image(g, bmp, ir, Px(5), ka);
            else Letter(g, ir, app.Name, ka);
            Gfx.TextIn(g, app.Name, Gfx.F(13, FontStyle.Regular), Gfx.A(hov ? Color.White : Color.FromArgb(215, 255, 255, 255), ka),
                new RectangleF(ir.Right + Px(10), r.Y, r.Width - size - Px(46), r.Height), StringAlignment.Near, StringAlignment.Center);
            if (IsPinnedPath(app.Path))
                Gfx.TextIn(g, ((char)0xE718).ToString(), Gfx.Icon(10), Gfx.A(Accent, ka),
                    new RectangleF(r.Right - Px(26), r.Y, Px(18), r.Height), StringAlignment.Center, StringAlignment.Center);
            if (!interactive) return;

            string path = app.Path, name = app.Name;
            Hit hit = app.Live ? AddHit(r, delegate { OpenProgram(path); }) : AddHit(r, delegate { });
            hit.Alt = delegate { OpenTrayActions(path, name); };
            hit.Quiet = !app.Live;   // a dimmed row has nothing to press
        }

        /// <summary>Search rows: apps, settings pages, files (once Windows Search has answered) and a web search row.</summary>
        void DrawResults(Graphics g, float a)
        {
            float pad = Px(16), y = Px(64), rowH = Px(44);
            for (int i = 0; i < results.Count; i++)
            {
                var it = results[i];
                var r = new RectangleF(pad, y + i * rowH, Px(MenuW) - 2 * pad, rowH - Px(4));
                bool sel = i == selected;
                if (sel || (it.Kind != SearchItem.KindPending && Hovered(r)))
                    Gfx.FillRound(g, r, Px(10), Gfx.A(Color.FromArgb(sel ? 52 : 26, 255, 255, 255), a));

                var ir = new RectangleF(r.X + Px(10), r.Y + (r.Height - Px(28)) / 2, Px(28), Px(28));
                if (it.Kind == SearchItem.KindApp)
                {
                    Bitmap bmp = GetIcon(it.Target);
                    if (bmp != null) Gfx.Image(g, bmp, ir, Px(6), a); else Letter(g, ir, it.Title, a);
                }
                else
                {
                    Gfx.FillRound(g, ir, Px(7), Gfx.A(Color.FromArgb(40, 255, 255, 255), a));
                    Gfx.TextIn(g, ((char)ResultGlyph(it.Kind)).ToString(), Gfx.Icon(13), Gfx.A(Color.White, a),
                        ir, StringAlignment.Center, StringAlignment.Center);
                }
                Gfx.TextIn(g, it.Title, Gfx.Semi(13), Gfx.A(Color.White, a),
                    new RectangleF(r.X + Px(50), r.Y + Px(5), r.Width - Px(60), Px(18)), StringAlignment.Near, StringAlignment.Center);
                Gfx.TextIn(g, it.Sub, Gfx.F(11, FontStyle.Regular), Gfx.A(Dim, a),
                    new RectangleF(r.X + Px(50), r.Y + Px(22), r.Width - Px(60), Px(16)), StringAlignment.Near, StringAlignment.Center);
                if (it.Kind != SearchItem.KindPending)
                {
                    var item = it;
                    AddHit(r, delegate { RunItem(item); });
                }
            }
        }

        static int ResultGlyph(int kind)
        {
            switch (kind)
            {
                case SearchItem.KindSetting: return 0xE713;   // gear
                case SearchItem.KindFile: return 0xE8A5;      // document
                case SearchItem.KindWeb: return 0xE774;       // globe
                default: return 0xE72C;                       // refresh: still searching
            }
        }

        /// <summary>Rebuilds the search rows when the query, the app list or the file search has changed.</summary>
        void UpdateResults()
        {
            List<SearchItem> files = query.Length >= 2 ? Search.CachedFiles(query) : null;
            if (resultsValid && resultsFor == query && ReferenceEquals(resultsFiles, files) && ReferenceEquals(resultsApps, apps)) return;
            resultsValid = true;
            resultsFor = query; resultsFiles = files; resultsApps = apps;

            var list = new List<SearchItem>();
            if (query.Length > 0)
            {
                // apps and settings are ranked together, the best match first
                var named = new List<SearchItem>();
                named.AddRange(Search.Apps(query, apps, 6));
                named.AddRange(Search.Pages(query, 3));
                named.Sort((x, y) => x.Score != y.Score ? y.Score.CompareTo(x.Score)
                                                        : string.Compare(x.Title, y.Title, StringComparison.CurrentCultureIgnoreCase));

                // file hits follow, up to two rows; the web search row is always last
                var fileRows = new List<SearchItem>();
                if (query.Length >= 2)
                {
                    if (files == null) fileRows.Add(new SearchItem { Kind = SearchItem.KindPending, Title = "Searching files…", Sub = "Windows Search" });
                    else for (int i = 0; i < files.Count && i < 2; i++) fileRows.Add(files[i]);
                }
                int room = ResultRows - 1 - fileRows.Count;
                while (named.Count > room) named.RemoveAt(named.Count - 1);
                list.AddRange(named);
                list.AddRange(fileRows);
                list.Add(Search.WebItem(query));
            }
            results = list;
            if (selected >= results.Count) selected = 0;
        }

        /// <summary>The bar at the bottom: four folders, the chevron (running programs and tray icons) and the power button; the power button opens sleep, lock, sign out, restart, shut down.</summary>
        void DrawBottomBar(Graphics g, float a)
        {
            float x0 = Px(16), y = Px(384), w = Px(MenuW) - 2 * Px(16), h = Px(36), gap = Px(6);
            Gfx.FillRound(g, new RectangleF(x0, y, w, h), Px(12), Gfx.A(Color.FromArgb(16, 255, 255, 255), a));
            if (pendingPower != null && (DateTime.Now - pendingPowerAt).TotalSeconds > 4) pendingPower = null;

            float cy = y + Px(3), chh = h - Px(6);
            var pb = new RectangleF(x0 + w - Px(6) - Px(30), cy, Px(30), chh);
            IconChip(g, pb, 0xE7E8, a, powerOpen,
                delegate { powerOpen = !powerOpen; pendingPower = null; lastRender = DateTime.MinValue; });

            // the chevron opens the list of running programs and tray icons, like the taskbar's arrow for hidden icons
            var cv = new RectangleF(pb.X - gap - Px(30), cy, Px(30), chh);
            trayAnchorL = cv;
            IconChip(g, cv, 0xE70E, a, trayOpen, delegate { SetTray(!trayOpen); });

            // the palette opens the appearance page; the folders make room for it
            var pal = new RectangleF(cv.X - gap - Px(30), cy, Px(30), chh);
            IconChip(g, pal, 0xE790, a, menuView == ViewLook, delegate { ToggleLook(); });

            float x = x0 + Px(6);
            float regionW = pal.X - gap - x;
            if (powerOpen)
            {
                float cwid = (regionW - 4 * gap) / 5f;
                PowerChip(g, new RectangleF(x, cy, cwid, chh), "Sleep", "sleep", false, a,
                    delegate { Quick.Sleep(); CloseMenu(false); });
                x += cwid + gap;
                PowerChip(g, new RectangleF(x, cy, cwid, chh), "Lock", "lock", false, a,
                    delegate { Quick.Lock(); CloseMenu(false); });
                x += cwid + gap;
                PowerChip(g, new RectangleF(x, cy, cwid, chh), "Sign out", "signout", true, a,
                    delegate { Quick.SignOut(); CloseMenu(false); });
                x += cwid + gap;
                PowerChip(g, new RectangleF(x, cy, cwid, chh), "Restart", "restart", true, a,
                    delegate { Quick.Restart(); CloseMenu(false); });
                x += cwid + gap;
                PowerChip(g, new RectangleF(x, cy, cwid, chh), "Shut down", "shutdown", true, a,
                    delegate { Quick.Shutdown(); CloseMenu(false); });
            }
            else
            {
                float fw = (regionW - 3 * gap) / 4f;
                BarChip(g, new RectangleF(x, cy, fw, chh), 0xE8B7, "File Explorer", a,
                    delegate { Quick.Open("shell:MyComputerFolder"); CloseMenu(false); });
                x += fw + gap;
                BarChip(g, new RectangleF(x, cy, fw, chh), 0xE8A5, "Documents", a,
                    delegate { Quick.Folder("Personal"); CloseMenu(false); });
                x += fw + gap;
                BarChip(g, new RectangleF(x, cy, fw, chh), 0xE896, "Downloads", a,
                    delegate { Quick.Folder("Downloads"); CloseMenu(false); });
                x += fw + gap;
                BarChip(g, new RectangleF(x, cy, fw, chh), 0xE713, "Settings", a,
                    delegate { Quick.Open("ms-settings:"); CloseMenu(false); });
            }
        }

        /// <summary>A power action. Restart, shut down and sign out need a second click within 4 s.</summary>
        void PowerChip(Graphics g, RectangleF r, string label, string id, bool confirm, float a, Action run)
        {
            bool armed = pendingPower == id;
            bool hov = Hovered(r);
            Gfx.FillRound(g, r, Px(9), Gfx.A(Color.FromArgb(hov ? 46 : 24, 255, 255, 255), a));
            Gfx.TextIn(g, armed ? "Confirm" : label, Gfx.F(12, FontStyle.Regular),
                Gfx.A(armed ? Red : (hov ? Color.White : Dim), a), r, StringAlignment.Center, StringAlignment.Center);
            AddHit(r, delegate { PowerAction(id, run, confirm); });
        }

        void PowerAction(string id, Action run, bool confirm)
        {
            bool armed = pendingPower == id && (DateTime.Now - pendingPowerAt).TotalSeconds <= 4;
            if (!confirm || armed) { pendingPower = null; run(); return; }
            pendingPower = id;
            pendingPowerAt = DateTime.Now;
            lastRender = DateTime.MinValue;
        }

        void BarChip(Graphics g, RectangleF r, int glyph, string label, float a, Action act)
        {
            bool hov = Hovered(r);
            Gfx.FillRound(g, r, Px(9), Gfx.A(Color.FromArgb(hov ? 40 : 0, 255, 255, 255), a));
            Gfx.TextIn(g, ((char)glyph).ToString(), Gfx.Icon(13), Gfx.A(Color.White, a),
                new RectangleF(r.X + Px(10), r.Y, Px(18), r.Height), StringAlignment.Center, StringAlignment.Center);
            Gfx.TextIn(g, label, Gfx.F(12, FontStyle.Regular), Gfx.A(hov ? Color.White : Dim, a),
                new RectangleF(r.X + Px(32), r.Y, r.Width - Px(36), r.Height), StringAlignment.Near, StringAlignment.Center);
            AddHit(r, act);
        }

        void IconChip(Graphics g, RectangleF r, int glyph, float a, bool on, Action act)
        {
            bool hov = Hovered(r);
            Color fill = on ? Color.FromArgb(hov ? 90 : 60, Accent) : Color.FromArgb(hov ? 40 : 0, 255, 255, 255);
            Gfx.FillRound(g, r, Px(9), Gfx.A(fill, a));
            Gfx.TextIn(g, ((char)glyph).ToString(), Gfx.Icon(14), Gfx.A(Color.White, a), r, StringAlignment.Center, StringAlignment.Center);
            AddHit(r, act);
        }

        void Tile(Graphics g, RectangleF r, string path, string label, float a, Action act, Action alt, bool pinMark)
        {
            bool hov = Hovered(r);
            Gfx.FillRound(g, r, Px(10), Color.FromArgb((int)((hov ? 60 : 18) * a), 255, 255, 255));
            float size = Px(30);
            var ir = new RectangleF(r.X + (r.Width - size) / 2, r.Y + Px(6), size, size);
            Bitmap bmp = GetIcon(path);
            if (bmp != null) Gfx.Image(g, bmp, ir, Px(6), a);
            else Letter(g, ir, label, a);
            Gfx.TextIn(g, label, Gfx.F(10, FontStyle.Regular), Gfx.A(hov ? Color.White : Dim, a),
                new RectangleF(r.X + Px(3), r.Y + Px(40), r.Width - Px(6), Px(16)), StringAlignment.Center, StringAlignment.Near);
            if (pinMark)
                Gfx.TextIn(g, ((char)0xE718).ToString(), Gfx.Icon(9), Gfx.A(Accent, a),
                    new RectangleF(r.Right - Px(16), r.Y + Px(4), Px(12), Px(12)), StringAlignment.Center, StringAlignment.Center);
            AddHit(r, act).Alt = alt;
        }

        /// <summary>The app's icon, or null while it is still being read (the letter tile shows meanwhile).</summary>
        Bitmap GetIcon(string path) { return AppMenu.IconFor(path); }

        void Letter(Graphics g, RectangleF r, string label, float a)
        {
            int hash = label.GetHashCode() & 0x7FFFFFFF;
            Color c = Color.FromArgb(255, 70 + hash % 110, 80 + (hash / 7) % 110, 130 + (hash / 13) % 110);
            Gfx.FillRound(g, r, Gfx.Sf(7), Gfx.A(c, a));
            string letter = string.IsNullOrEmpty(label) ? "?" : label.Substring(0, 1).ToUpper(ru);
            Gfx.TextIn(g, letter, Gfx.Semi(15), Gfx.A(Color.White, a), r, StringAlignment.Center, StringAlignment.Center);
        }

        void IconButton(Graphics g, char glyph, float x, float y, float size, float a, bool enabled, Action act)
        {
            var r = new RectangleF(x, y, size, size);
            if (enabled && Hovered(r)) Gfx.FillRound(g, r, Gfx.Sf(7), Gfx.A(Color.FromArgb(50, 255, 255, 255), a));
            Gfx.TextIn(g, glyph.ToString(), Gfx.Icon(size / Gfx.Scale * 0.46f), Gfx.A(enabled ? Color.White : Color.FromArgb(70, 255, 255, 255), a),
                r, StringAlignment.Center, StringAlignment.Center);
            if (enabled) AddHit(r, act);
        }

        void TextButton(Graphics g, RectangleF r, string text, float a, bool enabled, Action act)
        {
            bool hov = enabled && Hovered(r);
            if (hov) Gfx.FillRound(g, r, Px(7), Gfx.A(Color.FromArgb(40, 255, 255, 255), a));
            Color c = enabled ? (hov ? Color.White : Dim) : Color.FromArgb(70, 255, 255, 255);
            Gfx.TextIn(g, text, Gfx.F(11, FontStyle.Regular), Gfx.A(c, a), r, StringAlignment.Center, StringAlignment.Center);
            if (enabled) AddHit(r, act);
        }

        // ---------------- pieces ----------------

        float SegWidth(List<Seg> segs)
        {
            float w = 0, gap = Gfx.Sf(12);
            for (int i = 0; i < segs.Count; i++)
            {
                if (i > 0) w += gap;
                if (segs[i].Label.Length > 0) w += Measure.MeasureString(segs[i].Label, Gfx.F(12, FontStyle.Regular)).Width + Gfx.Sf(1);
                w += Measure.MeasureString(segs[i].Value, Gfx.Semi(segs[i].Label.Length > 0 ? 12 : 14)).Width;
            }
            return w;
        }

        void DrawSegs(Graphics g, List<Seg> segs, RectangleF r, float a)
        {
            float total = SegWidth(segs), gap = Gfx.Sf(12);
            float x = r.X + (r.Width - total) / 2;
            var lf = Gfx.F(12, FontStyle.Regular);
            for (int i = 0; i < segs.Count; i++)
            {
                if (i > 0) x += gap;
                var s = segs[i];
                if (s.Label.Length > 0)
                {
                    Gfx.Text(g, s.Label, lf, Gfx.A(Dim, a), x, r.Y + (r.Height - lf.Height) / 2);
                    x += g.MeasureString(s.Label, lf).Width + Gfx.Sf(1);
                }
                var vf = Gfx.Semi(s.Label.Length > 0 ? 12 : 14);
                Gfx.Text(g, s.Value, vf, Gfx.A(s.Color, a), x, r.Y + (r.Height - vf.Height) / 2);
                x += g.MeasureString(s.Value, vf).Width;
            }
        }

        /// <summary>Registers a clickable area given in frame coordinates of the island's own drawing.</summary>
        Hit AddHit(RectangleF localRect, Action act)
        {
            var hit = new Hit { R = WinRect(localRect), Do = act };
            hits.Add(hit);
            return hit;
        }

        RectangleF WinRect(RectangleF localRect)
        {
            var r = localRect;
            r.Offset(pill.X, pill.Y);
            return r;
        }

        bool Hovered(RectangleF localRect)
        {
            var p = new PointF(cursorNow.X - Left - pill.X, cursorNow.Y - Top - pill.Y);
            return localRect.Contains(p);
        }

        void SwitchRow(Graphics g, float x, float y, float w, string label, Font f, bool on, bool enabled, float a, Action act)
        {
            float k = enabled ? a : a * 0.4f;
            Gfx.TextIn(g, label, f, Gfx.A(Color.White, k), new RectangleF(x, y, w, Gfx.Sf(22)), StringAlignment.Near, StringAlignment.Center);
            float sw = Gfx.Sf(36), sh = Gfx.Sf(20);
            var tr = new RectangleF(x + w - sw, y + Gfx.Sf(1), sw, sh);
            Gfx.FillRound(g, tr, sh / 2, Gfx.A(on ? Accent : Color.FromArgb(70, 255, 255, 255), k));
            float d = sh - Gfx.Sf(4);
            float kx = on ? tr.Right - d - Gfx.Sf(2) : tr.X + Gfx.Sf(2);
            using (var b = new SolidBrush(Gfx.A(Color.White, k))) g.FillEllipse(b, kx, tr.Y + Gfx.Sf(2), d, d);
            if (enabled) AddHit(new RectangleF(x, y - Gfx.Sf(3), w, Gfx.Sf(28)), act);
        }

        void Chip(Graphics g, RectangleF r, string text, bool on, bool enabled, float a, Action act)
        {
            float k = enabled ? a : a * 0.35f;
            bool hov = enabled && Hovered(r);
            Color fill = on ? Color.FromArgb(hov ? 90 : 60, Accent) : Color.FromArgb(hov ? 34 : 18, 255, 255, 255);
            Gfx.FillRound(g, r, Gfx.Sf(9), Gfx.A(fill, k));
            if (on)
                using (var p = Gfx.Round(r, Gfx.Sf(9)))
                using (var pen = new Pen(Gfx.A(Accent, k), 1f)) g.DrawPath(pen, p);
            Gfx.TextIn(g, text, Gfx.F(12, on ? FontStyle.Bold : FontStyle.Regular), Gfx.A(on ? Color.White : Dim, k), r,
                StringAlignment.Center, StringAlignment.Center);
            if (enabled) AddHit(r, act);
        }

        void Button(Graphics g, char glyph, float cx, float cy, float size, float a, bool enabled, Action act)
        {
            var r = new RectangleF(cx - Gfx.Sf(22), cy - Gfx.Sf(18), Gfx.Sf(44), Gfx.Sf(36));
            if (enabled && Hovered(r)) Gfx.FillRound(g, r, Gfx.Sf(12), Gfx.A(Color.FromArgb(40, 255, 255, 255), a));
            Gfx.TextIn(g, glyph.ToString(), Gfx.Icon(size), Gfx.A(enabled ? Color.White : Color.FromArgb(90, 255, 255, 255), a),
                r, StringAlignment.Center, StringAlignment.Center);
            if (enabled) AddHit(r, act);
        }

        void Note(Graphics g, RectangleF r, float a)
        {
            Gfx.FillRound(g, r, Math.Min(Gfx.Sf(14), r.Width / 3), Gfx.A(Color.FromArgb(255, 40, 40, 46), a));
            Gfx.TextIn(g, ((char)0xE8D6).ToString(), Gfx.Icon(r.Height * 0.45f / Gfx.Scale), Gfx.A(Accent, a), r,
                StringAlignment.Center, StringAlignment.Center);
        }

        void Equalizer(Graphics g, float x, float cy, float maxH, bool playing, float a)
        {
            double t = DateTime.Now.TimeOfDay.TotalSeconds;
            float bw = Gfx.Sf(3), gap = Gfx.Sf(3);
            double[] speed = { 7.1, 9.3, 6.2, 8.4 };
            double[] phase = { 0.0, 1.3, 2.1, 0.7 };
            for (int i = 0; i < 4; i++)
            {
                float h = playing ? (float)(0.3 + 0.7 * Math.Abs(Math.Sin(t * speed[i] + phase[i]))) * maxH : Gfx.Sf(3);
                Gfx.FillRound(g, new RectangleF(x + i * (bw + gap), cy - h / 2, bw, h), bw / 2, Gfx.A(Accent, a));
            }
        }

        static string Join(string a, string b)
        {
            if (string.IsNullOrEmpty(b)) return a;
            if (string.IsNullOrEmpty(a)) return b;
            return a + " — " + b;
        }
    }
}
