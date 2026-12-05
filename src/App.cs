using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FusionDesk
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // The scheduled tasks start the program with "/logon" (at sign-in) or "/watchdog" (every 5 minutes). A copy that
            // finds the program running stays silent then, and the watchdog does not bring back a program the user closed.
            bool fromTask = Array.IndexOf(args, "/logon") >= 0 || Array.IndexOf(args, "/watchdog") >= 0;
            bool watchdog = Array.IndexOf(args, "/watchdog") >= 0;
            bool created;
            using (var mutex = new Mutex(true, "FusionDesk_SingleInstance", out created))
            {
                if (!created)
                {
                    if (!fromTask) MessageBox.Show("FusionDesk уже запущен — значок в трее.", "FusionDesk");
                    return;
                }
                if (watchdog && StoppedByUser()) return;
                SetStoppedByUser(false);   // any other start means the program is wanted again
                // Never die silently: log every error and keep running.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e) { Log("UI", e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e) { Log("FATAL", e.ExceptionObject as Exception); };

                Native.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // At Windows startup the shell may not be ready yet: wait for the taskbar (max 60 s).
                for (int i = 0; i < 120 && Native.FindWindow("Shell_TrayWnd", null) == IntPtr.Zero; i++) Thread.Sleep(500);

                Log("START", null);
                Gfx.Init();
                Application.Run(new FusionContext());
                Log("EXIT", null);
            }
        }

        public static void Log(string tag, Exception ex)
        {
            Info(tag, ex == null ? "" : ex.ToString());
        }

        /// <summary>The mark of "closed on purpose": Exit writes it, and the watchdog task leaves a marked program alone.</summary>
        static string StopMark { get { return System.IO.Path.Combine(Settings.Dir, "stopped.flag"); } }

        public static bool StoppedByUser()
        {
            return System.IO.File.Exists(StopMark);
        }

        public static void SetStoppedByUser(bool on)
        {
            try
            {
                if (on)
                {
                    System.IO.Directory.CreateDirectory(Settings.Dir);
                    System.IO.File.WriteAllText(StopMark, "exit\r\n");
                }
                else if (System.IO.File.Exists(StopMark)) System.IO.File.Delete(StopMark);
            }
            catch { }
        }

        /// <summary>A line in the log without an exception (start-up, a feature that is working).</summary>
        public static void Info(string tag, string text)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Settings.Dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(Settings.Dir, "log.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + tag + "] " + text + "\r\n");
            }
            catch { }
        }
    }

    class FusionContext : ApplicationContext
    {
        readonly Settings settings;
        readonly TaskbarManager taskbar;
        readonly MediaService media = new MediaService();
        readonly List<Widget> widgets = new List<Widget>();
        readonly Island island;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer sysTimer = new System.Windows.Forms.Timer();
        ContextMenuStrip mainMenu;

        /// <summary>The language the menu was built in: the menu is built again when the language in use changes.</summary>
        string menuLang;

        /// <summary>The choices of the language submenu: the value of the setting and the text of the choice.</summary>
        static readonly string[][] LanguageChoices =
        {
            new[] { "auto", "Как в Windows" },
            new[] { "ru", "Русский" },
            new[] { "en", "English" },
        };

        /// <summary>The choices of the island submenus: each one's setting, default and value, so that the one in use is marked.</summary>
        readonly List<ToolStripMenuItem> islandChoices = new List<ToolStripMenuItem>();
        class IslandChoiceTag { public string Key; public int Def, Value; }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public FusionContext()
        {
            settings = Settings.Load();
            Loc.Refresh(settings.Get("ui.language", "auto"));   // before the island and the menu, which draw in this language
            Program.Info("SETTINGS", settings.Count + " settings" + (settings.Restored ? ", restored from the backup" : "") +
                (settings.UsedDefaults ? ", defaults" : "") + (PhotoFileExists(settings) ? ", photo yes" : ", photo no"));
            SysMonitor.Update();
            media.Start();

            taskbar = new TaskbarManager(settings);
            if (settings.GetBool("taskbar.enabled", true)) taskbar.Start();

            widgets.Add(new DiskWidget(settings));
            foreach (var w in widgets)
            {
                if (w.Enabled2) { w.Show(); w.RenderNow(); }
            }

            island = new Island(settings, media);
            AppMenu.CachedApps();   // starts reading the app list in the background
            if (settings.GetBool("island.enabled", true)) island.SetEnabled(true);
            // the island's gear button and right click open the same menu as the tray icon
            island.SettingsRequested += delegate (Point p) { mainMenu.Show(p); };
            SystemBar.Apply(settings, settings.GetBool("bar.hide", true));

            sysTimer.Interval = 1000;
            sysTimer.Tick += delegate
            {
                SysMonitor.Update();
                foreach (var w in widgets) if (w.Visible) w.RenderNow();
                if (settings.GetBool("bar.hide", true)) SystemBar.Enforce();
                // the language: "as in Windows" follows the display language every second. The island draws at once;
                // the menu is built again as soon as it is closed, so that it is never replaced while it is open.
                if (Loc.Refresh(settings.Get("ui.language", "auto"))) island.LanguageChanged();
                if (Loc.Lang != menuLang && !mainMenu.Visible) RebuildMenu();
            };
            sysTimer.Start();

            tray.Icon = Gfx.AppIcon();
            tray.Text = "FusionDesk";
            // the autostart: the logon task, or the older Run-key entry moved into it. The tasks are written again at every
            // start, so that they carry the current arguments.
            if (HasRunEntry()) SetAutostart(true);
            else
            {
                autostartOn = TaskExists();
                if (autostartOn) { CreateLogonTask(); CreateWatchdogTask(); }
            }
            mainMenu = BuildMenu();
            tray.ContextMenuStrip = mainMenu;
            tray.Visible = true;
            if (settings.UsedDefaults)
            {
                tray.Text = Loc.T("FusionDesk: настройки по умолчанию");
                tray.ShowBalloonTip(8000, Loc.T("Настройки не найдены"), Loc.T("Файла настроек нет, и резервной копии тоже. Программа запущена с настройками по умолчанию."), ToolTipIcon.Warning);
            }
            else tray.ShowBalloonTip(2500, Loc.T("FusionDesk запущен"), Loc.T("Панель задач, виджеты и Dynamic Island. Настройки — правый клик по значку."), ToolTipIcon.Info);
        }

        ContextMenuStrip BuildMenu()
        {
            var menu = new ContextMenuStrip();
            var title = new ToolStripMenuItem("FusionDesk") { Enabled = false };
            menu.Items.Add(title);
            menu.Items.Add(new ToolStripSeparator());

            // ---- Bottom taskbar: hidden by default, the island replaces it ----
            var barHide = new ToolStripMenuItem("Скрыть нижнюю панель Windows (вместо неё островок)");
            barHide.Click += delegate
            {
                bool hide = !settings.GetBool("bar.hide", true);
                settings.SetBool("bar.hide", hide);
                SystemBar.Apply(settings, hide);
            };
            menu.Items.Add(barHide);
            menu.Items.Add(new ToolStripSeparator());

            // ---- Taskbar ----
            var tb = new ToolStripMenuItem("Панель задач");
            var tbOn = new ToolStripMenuItem("Включить стилизацию");
            tbOn.Click += delegate
            {
                bool on = !settings.GetBool("taskbar.enabled", true);
                settings.SetBool("taskbar.enabled", on);
                if (on) taskbar.Start(); else taskbar.Stop();
            };
            tb.DropDownItems.Add(tbOn);
            tb.DropDownItems.Add(new ToolStripSeparator());
            var modeItems = new List<ToolStripMenuItem>();
            for (int i = 0; i < TaskbarManager.Modes.Length; i++)
            {
                string m = TaskbarManager.Modes[i];
                var it = new ToolStripMenuItem(TaskbarManager.ModeNames[i]) { Tag = m };
                it.Click += delegate { taskbar.Mode = m; };
                modeItems.Add(it);
                tb.DropDownItems.Add(it);
            }
            tb.DropDownItems.Add(new ToolStripSeparator());

            var maxMenu = new ToolStripMenuItem("Когда окно развёрнуто");
            var maxItems = new List<ToolStripMenuItem>();
            var same = new ToolStripMenuItem("Как обычно") { Tag = "same" };
            same.Click += delegate { taskbar.MaxMode = "same"; };
            maxItems.Add(same); maxMenu.DropDownItems.Add(same);
            for (int i = 0; i < TaskbarManager.Modes.Length; i++)
            {
                string m = TaskbarManager.Modes[i];
                var it = new ToolStripMenuItem(TaskbarManager.ModeNames[i]) { Tag = m };
                it.Click += delegate { taskbar.MaxMode = m; };
                maxItems.Add(it); maxMenu.DropDownItems.Add(it);
            }
            tb.DropDownItems.Add(maxMenu);

            var color = new ToolStripMenuItem("Цвет оттенка…");
            color.Click += delegate
            {
                using (var dlg = new ColorDialog { FullOpen = true, Color = Color.FromArgb(255, taskbar.Tint) })
                    if (dlg.ShowDialog() == DialogResult.OK) taskbar.Tint = Color.FromArgb(taskbar.Tint.A, dlg.Color);
            };
            tb.DropDownItems.Add(color);
            var opacity = new ToolStripMenuItem("Непрозрачность оттенка");
            var opItems = new List<ToolStripMenuItem>();
            foreach (int pct in new[] { 0, 10, 25, 50, 75, 100 })
            {
                int p = pct;
                var it = new ToolStripMenuItem(p + "%") { Tag = p };
                it.Click += delegate { taskbar.Tint = Color.FromArgb((int)Math.Round(p * 2.55), taskbar.Tint); };
                opItems.Add(it); opacity.DropDownItems.Add(it);
            }
            tb.DropDownItems.Add(opacity);
            menu.Items.Add(tb);

            // ---- Widgets ----
            var wm = new ToolStripMenuItem("Виджеты");
            var widgetItems = new List<ToolStripMenuItem>();
            foreach (var w in widgets)
            {
                var widget = w;
                var it = new ToolStripMenuItem(w.Title) { Tag = w };
                it.Click += delegate
                {
                    widget.Enabled2 = !widget.Enabled2;
                    if (widget.Enabled2) { widget.Show(); widget.RenderNow(); } else widget.Hide();
                };
                widgetItems.Add(it); wm.DropDownItems.Add(it);
            }
            wm.DropDownItems.Add(new ToolStripSeparator());
            var lockIt = new ToolStripMenuItem("Заблокировать позиции");
            lockIt.Click += delegate { settings.SetBool("widgets.locked", !settings.GetBool("widgets.locked", false)); };
            wm.DropDownItems.Add(lockIt);
            var reset = new ToolStripMenuItem("Сбросить расположение");
            reset.Click += delegate
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                int y = wa.Top + Gfx.S(250);
                foreach (var w in widgets)
                {
                    w.Location = new Point(wa.Right - w.Width - Gfx.S(24), y);
                    settings.SetInt("widget." + w.Id + ".x", w.Left);
                    settings.SetInt("widget." + w.Id + ".y", w.Top);
                    if (w.Visible) { w.RenderNow(); y += w.Height + Gfx.S(14); }
                }
            };
            wm.DropDownItems.Add(reset);
            menu.Items.Add(wm);

            // ---- Island ----
            var isl = new ToolStripMenuItem("Dynamic Island");
            isl.Click += delegate
            {
                bool on = !settings.GetBool("island.enabled", true);
                settings.SetBool("island.enabled", on);
                island.SetEnabled(on);
            };
            menu.Items.Add(isl);
            var islSys = new ToolStripMenuItem("Нагрузка в островке");
            islSys.Click += delegate { island.ShowSystem = !island.ShowSystem; };
            menu.Items.Add(islSys);
            var winKey = new ToolStripMenuItem("Клавиша Win открывает меню островка");
            winKey.Click += delegate { island.WinKeyMenu = !island.WinKeyMenu; };
            menu.Items.Add(winKey);

            // the island's height, its distance from the top and its shift: saved in settings, applied at once
            var islPos = new ToolStripMenuItem("Положение и высота островка");
            islPos.DropDownItems.Add(IslandChoice("Высота", "island.height", 34, new[] { 26, 34, 42, 50 },
                new[] { "26 px", "34 px (как было)", "42 px", "50 px" }));
            islPos.DropDownItems.Add(IslandChoice("Отступ сверху", "island.top", 6, new[] { 0, 6, 16, 30 },
                new[] { "0 px (у края)", "6 px (как было)", "16 px", "30 px" }));
            islPos.DropDownItems.Add(IslandChoice("Сдвиг по горизонтали", "island.shift", 0, new[] { -200, 0, 200 },
                new[] { "Левее", "По центру (как было)", "Правее" }));
            menu.Items.Add(islPos);

            var accent = new ToolStripMenuItem("Цвет акцента…");
            accent.Click += delegate
            {
                using (var dlg = new ColorDialog { FullOpen = true, Color = settings.GetColor("accent", Color.FromArgb(255, 90, 200, 250)) })
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        settings.SetColor("accent", Color.FromArgb(255, dlg.Color));
                        foreach (var w in widgets) w.RenderNow();
                    }
            };
            menu.Items.Add(accent);

            // ---- Language: as in Windows (the default), or Russian or English by hand. The island's RU / EN chips set the same value.
            var langMenu = new ToolStripMenuItem("Язык");
            var langItems = new List<ToolStripMenuItem>();
            foreach (string[] choice in LanguageChoices)
            {
                string value = choice[0];
                var it = new ToolStripMenuItem(choice[1]) { Tag = value };
                it.Click += delegate
                {
                    settings.Set("ui.language", value);
                    Loc.Refresh(value);
                    island.LanguageChanged();   // the menu itself is built again when it is closed
                };
                langItems.Add(it);
                langMenu.DropDownItems.Add(it);
            }
            menu.Items.Add(langMenu);

            menu.Items.Add(new ToolStripSeparator());
            var autostart = new ToolStripMenuItem("Запускать вместе с Windows");
            autostart.Click += delegate { SetAutostart(!autostartOn); };
            menu.Items.Add(autostart);
            menu.Items.Add("Папка настроек", null, delegate
            {
                System.IO.Directory.CreateDirectory(Settings.Dir);
                System.Diagnostics.Process.Start("explorer.exe", Settings.Dir);
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Выход", null, delegate { Quit(); });

            menu.Opening += delegate
            {
                bool tbEnabled = settings.GetBool("taskbar.enabled", true);
                tbOn.Checked = tbEnabled;
                foreach (var it in modeItems) { it.Checked = (string)it.Tag == taskbar.Mode; it.Enabled = tbEnabled; }
                foreach (var it in maxItems) it.Checked = (string)it.Tag == taskbar.MaxMode;
                maxMenu.Enabled = color.Enabled = opacity.Enabled = tbEnabled;
                int alphaPct = (int)Math.Round(taskbar.Tint.A / 2.55);
                foreach (var it in opItems) it.Checked = (int)it.Tag == alphaPct;
                foreach (var it in widgetItems) it.Checked = ((Widget)it.Tag).Enabled2;
                lockIt.Checked = settings.GetBool("widgets.locked", false);
                isl.Checked = settings.GetBool("island.enabled", true);
                islSys.Checked = island.ShowSystem;
                winKey.Checked = island.WinKeyMenu;
                foreach (var it in islandChoices)
                {
                    var c = (IslandChoiceTag)it.Tag;
                    it.Checked = settings.GetInt(c.Key, c.Def) == c.Value;
                }
                autostart.Checked = autostartOn;
                barHide.Checked = settings.GetBool("bar.hide", true);
                foreach (var it in langItems) it.Checked = (string)it.Tag == settings.Get("ui.language", "auto");
            };
            menuLang = Loc.Lang;
            Localise(menu.Items);   // the texts above are Russian: they are the keys of the translation
            return menu;
        }

        /// <summary>Builds the menu again in the language in use. The tray and the island take the new menu; the old one is disposed.</summary>
        void RebuildMenu()
        {
            ContextMenuStrip old = mainMenu;
            islandChoices.Clear();
            mainMenu = BuildMenu();
            tray.ContextMenuStrip = mainMenu;
            old.Dispose();
        }

        /// <summary>Puts the texts of a menu into the language in use: the Russian text is the key of its translation.</summary>
        static void Localise(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                item.Text = Loc.T(item.Text);
                var group = item as ToolStripDropDownItem;
                if (group != null) Localise(group.DropDownItems);
            }
        }

        /// <summary>Whether the logon task exists. Read once at start and changed only by SetAutostart (no process per menu opening).</summary>
        bool autostartOn;

        const string AutostartTask = "FusionDesk";

        /// <summary>The logon task: FusionDesk starts 20 s after this user signs in and is not stopped after 3 days.</summary>
        const string LogonTaskXml = @"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>FusionDesk: starts when you sign in to Windows.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{USER}</UserId>
      <Delay>PT20S</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{USER}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{EXE}</Command>
      <Arguments>/logon</Arguments>
      <WorkingDirectory>{DIR}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        /// <summary>The name of the watchdog task.</summary>
        const string WatchdogTaskName = "FusionDesk watchdog";

        /// <summary>
        /// The watchdog task: every 5 minutes Windows starts FusionDesk with "/watchdog" when it is not running, so that a crash
        /// brings it back. The program stays quiet when it runs already, and when the user chose Exit.
        /// </summary>
        const string WatchdogTaskXml = @"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>FusionDesk: starts the program again every 5 minutes when it is not running (after a crash), unless the user chose Exit.</Description>
  </RegistrationInfo>
  <Triggers>
    <TimeTrigger>
      <Repetition>
        <Interval>PT5M</Interval>
        <StopAtDurationEnd>false</StopAtDurationEnd>
      </Repetition>
      <StartBoundary>2020-01-01T00:00:00</StartBoundary>
      <Enabled>true</Enabled>
    </TimeTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{USER}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{EXE}</Command>
      <Arguments>/watchdog</Arguments>
      <WorkingDirectory>{DIR}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        void SetAutostart(bool on)
        {
            if (on)
            {
                autostartOn = CreateLogonTask();
                CreateWatchdogTask();
                if (autostartOn) RemoveRunEntry();   // the old Run entry would start a second copy at sign-in
            }
            else
            {
                RunSchtasks("/delete /f /tn \"" + AutostartTask + "\"");
                RunSchtasks("/delete /f /tn \"" + WatchdogTaskName + "\"");
                RemoveRunEntry();
                autostartOn = false;
            }
        }

        /// <summary>Registers the logon task for this user. True when Windows accepted it.</summary>
        bool CreateLogonTask()
        {
            return RegisterTask(AutostartTask, LogonTaskXml);
        }

        /// <summary>Registers the watchdog task for this user. True when Windows accepted it.</summary>
        bool CreateWatchdogTask()
        {
            return RegisterTask(WatchdogTaskName, WatchdogTaskXml);
        }

        /// <summary>Writes a task from an XML template, for this user and with this program's path, and registers it.</summary>
        bool RegisterTask(string name, string template)
        {
            string exe = Application.ExecutablePath;
            string xml = template
                .Replace("{USER}", System.Security.SecurityElement.Escape(Environment.UserDomainName + "\\" + Environment.UserName))
                .Replace("{EXE}", System.Security.SecurityElement.Escape(exe))
                .Replace("{DIR}", System.Security.SecurityElement.Escape(System.IO.Path.GetDirectoryName(exe)));
            string file = System.IO.Path.Combine(Settings.Dir, "autostart.xml");
            try
            {
                System.IO.Directory.CreateDirectory(Settings.Dir);
                System.IO.File.WriteAllText(file, xml, System.Text.Encoding.Unicode);   // schtasks reads this UTF-16 file
                int code = RunSchtasks("/create /f /tn \"" + name + "\" /xml \"" + file + "\"");
                Program.Info("AUTOSTART", (code == 0 ? "task registered: " : "task failed (exit " + code + "): ") + name);
                return code == 0;
            }
            catch (Exception ex)
            {
                Program.Log("AUTOSTART", ex);
                return false;
            }
            finally
            {
                try { System.IO.File.Delete(file); } catch { }
            }
        }

        static bool TaskExists()
        {
            return RunSchtasks("/query /tn \"" + AutostartTask + "\"") == 0;
        }

        /// <summary>Runs schtasks.exe without a console window and returns its exit code (-1 when it could not run).</summary>
        static int RunSchtasks(string args)
        {
            try
            {
                var info = new System.Diagnostics.ProcessStartInfo(Environment.SystemDirectory + "\\schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true };
                using (var p = System.Diagnostics.Process.Start(info))
                {
                    p.WaitForExit();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                Program.Log("AUTOSTART", ex);
                return -1;
            }
        }

        /// <summary>The Run-key entry of the older versions.</summary>
        static bool HasRunEntry()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue("FusionDesk") != null;
        }

        static void RemoveRunEntry()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (k != null) k.DeleteValue("FusionDesk", false);
        }

        /// <summary>One island setting as a submenu of choices. Each choice saves the setting and applies the island's layout at once.</summary>
        ToolStripMenuItem IslandChoice(string title, string key, int def, int[] values, string[] names)
        {
            var sub = new ToolStripMenuItem(title);
            for (int i = 0; i < values.Length; i++)
            {
                int v = values[i];
                var it = new ToolStripMenuItem(names[i]) { Tag = new IslandChoiceTag { Key = key, Def = def, Value = v } };
                it.Click += delegate { settings.SetInt(key, v); island.ApplyLayout(); };
                islandChoices.Add(it);
                sub.DropDownItems.Add(it);
            }
            return sub;
        }

        /// <summary>Whether the normal profile's photo file is there, as the settings name it.</summary>
        static bool PhotoFileExists(Settings s)
        {
            string photo = s.Get("look.normal.photo", "");
            return photo.Length > 0 && System.IO.File.Exists(System.IO.Path.Combine(Settings.Dir, photo));
        }

        void Quit()
        {
            Program.SetStoppedByUser(true);   // the watchdog leaves a program the user closed alone
            sysTimer.Stop();
            taskbar.Stop();
            SystemBar.Apply(settings, false);   // give the bottom taskbar back before exiting
            media.Stop();
            tray.Visible = false;
            tray.Dispose();
            ExitThread();
        }
    }
}
