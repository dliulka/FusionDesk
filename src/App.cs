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
                    if (!fromTask) MessageBox.Show("FusionDesk is already running — its icon is in the tray.", "FusionDesk");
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

    class FusionContext : ApplicationContext, ISettingsHost
    {
        readonly Settings settings;
        readonly TaskbarManager taskbar;
        readonly MediaService media = new MediaService();
        readonly List<Widget> widgets = new List<Widget>();
        readonly Island island;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer sysTimer = new System.Windows.Forms.Timer();
        ContextMenuStrip mainMenu;
        SettingsWindow settingsWindow;

        /// <summary>The newer release that GitHub reported (its tag, for example v1.0.4); null while this program is the newest.</summary>
        string updateTag;
        ToolStripMenuItem updateItem;
        System.Windows.Forms.Timer updateTimer;

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public FusionContext()
        {
            settings = Settings.Load();
            Program.Info("SETTINGS", settings.Count + " settings" + (settings.Restored ? ", restored from the backup" : "") +
                (settings.UsedDefaults ? ", defaults" : "") + (PhotoFileExists(settings) ? ", photo yes" : ", photo no"));
            SysMonitor.Update();
            media.Start();

            taskbar = new TaskbarManager(settings);
            if (settings.GetBool("taskbar.enabled", true)) taskbar.Start();

            // the widgets are cards of the island: they have no windows of their own on the desktop
            widgets.Add(new DiskWidget(settings));
            widgets.Add(new BatteryWidget(settings));

            island = new Island(settings, media, widgets);
            AppMenu.CachedApps();   // starts reading the app list in the background
            if (settings.GetBool("island.enabled", true)) island.SetEnabled(true);
            // the gear button on the island opens the settings window
            island.SettingsRequested += delegate { OpenSettings(); };
            SystemBar.Apply(settings, settings.GetBool("bar.hide", true));

            sysTimer.Interval = 1000;
            sysTimer.Tick += delegate
            {
                SysMonitor.Update();
                if (settings.GetBool("bar.hide", true)) SystemBar.Enforce();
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
                tray.Text = "FusionDesk: default settings";
                tray.ShowBalloonTip(8000, "Settings not found", "There is no settings file and no backup. The program has started with the default settings.", ToolTipIcon.Warning);
            }
            else tray.ShowBalloonTip(2500, "FusionDesk is running", "Taskbar, widgets and Dynamic Island. Settings: the gear on the island.", ToolTipIcon.Info);

            // the update check: about 40 s after the start, then once a day; it asks GitHub on a background thread
            updateTimer = new System.Windows.Forms.Timer { Interval = 40000 };
            updateTimer.Tick += delegate { updateTimer.Interval = 24 * 60 * 60 * 1000; StartUpdateCheck(); };
            updateTimer.Start();
            tray.BalloonTipClicked += delegate { if (updateTag != null) OpenUpdatePage(); };
        }

        ContextMenuStrip BuildMenu()
        {
            // The tray menu is short: the settings are in the settings window, opened with the gear on the island.
            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("FusionDesk " + AppInfo.Version) { Enabled = false });

            // the update offer: hidden until GitHub has a newer release, then it opens the download page
            updateItem = new ToolStripMenuItem("Update available") { Visible = false };
            updateItem.Click += delegate { OpenUpdatePage(); };
            menu.Items.Add(updateItem);
            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add("Settings…", null, delegate { OpenSettings(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Quit(); });
            return menu;
        }

        /// <summary>Opens the settings window. It is made the first time and then reused.</summary>
        void OpenSettings()
        {
            if (settingsWindow == null || settingsWindow.IsDisposed) settingsWindow = new SettingsWindow(settings, widgets, this);
            settingsWindow.Open();
        }

        // ---- the settings window (ISettingsHost) ----

        /// <summary>A setting was saved: the program applies it now.</summary>
        public void Applied(string key)
        {
            switch (key)
            {
                case "island.enabled": island.SetEnabled(settings.GetBool(key, true)); break;
                case "island.system": island.ShowSystem = settings.GetBool(key, true); break;
                case "island.winkey": island.WinKeyMenu = settings.GetBool(key, true); break;
                case "island.height":
                case "island.top":
                case "island.shift": island.ApplyLayout(); break;
                case "island.night":
                case "island.anim": island.Redraw(); break;
                case "bar.hide": SystemBar.Apply(settings, settings.GetBool(key, true)); break;
                case "taskbar.enabled":
                    if (settings.GetBool(key, true)) taskbar.Start(); else taskbar.Stop();
                    break;
                case "taskbar.mode": taskbar.Mode = settings.Get(key, "clear"); break;
                case "taskbar.maxmode": taskbar.MaxMode = settings.Get(key, "same"); break;
                case "accent":
                    island.WidgetsChanged();   // the island and its cards take the new colour at once
                    break;
                default:
                    // a widget switch: the island shows the cards of the widgets that are on
                    if (key.StartsWith("widget.", StringComparison.Ordinal)) island.WidgetsChanged();
                    break;
            }
        }

        /// <summary>An action of the settings window that is not a setting.</summary>
        public void Run(string action)
        {
            switch (action)
            {
                case "open-folder":
                    System.IO.Directory.CreateDirectory(Settings.Dir);
                    System.Diagnostics.Process.Start("explorer.exe", Settings.Dir);
                    break;
                case "update": OpenUpdatePage(); break;
                case "exit": Quit(); break;
            }
        }

        /// <summary>Starts FusionDesk with Windows: the logon task (see SetAutostart).</summary>
        public bool Autostart
        {
            get { return autostartOn; }
            set { SetAutostart(value); }
        }

        /// <summary>The newer release that GitHub reported, or null while this program is the newest.</summary>
        public string UpdateTag { get { return updateTag; } }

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

        /// <summary>Whether the normal profile's photo file is there, as the settings name it.</summary>
        static bool PhotoFileExists(Settings s)
        {
            string photo = s.Get("look.normal.photo", "");
            return photo.Length > 0 && System.IO.File.Exists(System.IO.Path.Combine(Settings.Dir, photo));
        }

        /// <summary>Asks GitHub for a newer release, on a background thread. The setting is read here, on the UI thread.</summary>
        void StartUpdateCheck()
        {
            if (!settings.GetBool("update.check", true)) return;
            var ui = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string tag = UpdateCheck.NewerTag();
                if (tag != null && ui != null) ui.Post(delegate { OfferUpdate(tag); }, null);
            });
        }

        /// <summary>A newer release exists: the menu gets an item for it, and the tray shows a message that opens its page.</summary>
        void OfferUpdate(string tag)
        {
            updateTag = tag;
            updateItem.Text = "Update available: " + tag;
            updateItem.Visible = true;
            if (settingsWindow != null) settingsWindow.Reflow();
            tray.ShowBalloonTip(10000, "FusionDesk update", "Version " + tag + " is available. Click here to open the download page.", ToolTipIcon.Info);
        }

        void OpenUpdatePage()
        {
            System.Diagnostics.Process.Start(UpdateCheck.Page);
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
