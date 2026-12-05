using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace FusionDesk
{
    class AppEntry { public string Name, Path; }

    class WinEntry { public IntPtr H; public string Title, Path; }

    /// <summary>Installed apps and open windows, shown in the island's app menu.</summary>
    static class AppMenu
    {
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(IntPtr proc, uint flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        const uint GW_OWNER = 4;
        const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, SW_RESTORE = 9, SW_SHOW = 5;
        const uint PROCESS_QUERY_LIMITED = 0x1000, WM_CLOSE = 0x0010;

        static readonly object gate = new object();
        static List<AppEntry> cache = new List<AppEntry>();
        static bool loading;
        static DateTime cacheAt = DateTime.MinValue;

        /// <summary>
        /// The app list. It never blocks the UI: the list is read on a background (STA, needed for COM) thread at start-up
        /// and refreshed every 5 minutes, so newly installed apps appear without a restart.
        /// </summary>
        public static List<AppEntry> CachedApps()
        {
            lock (gate)
            {
                if (!loading && (DateTime.Now - cacheAt).TotalMinutes > 5)
                {
                    loading = true;
                    var t = new System.Threading.Thread(ReloadApps);
                    t.IsBackground = true;
                    t.SetApartmentState(System.Threading.ApartmentState.STA);
                    t.Start();
                }
                return cache;
            }
        }

        static void ReloadApps()
        {
            List<AppEntry> fresh = null;
            try { fresh = LoadApps(); }
            catch (Exception ex) { Program.Log("APPS", ex); }
            lock (gate)
            {
                if (fresh != null && fresh.Count > 0) cache = fresh;
                cacheAt = DateTime.Now;
                loading = false;
            }
            // first start: pin the apps the user launches most (runs once, see Pins)
            if (fresh != null && fresh.Count > 0)
            {
                try { Pins.EnsureDefaults(fresh); }
                catch (Exception ex) { Program.Log("PINS", ex); }
            }
        }

        /// <summary>
        /// Everything in the Start menu's "All apps" list (classic apps, Settings, Calculator, Store apps), read from
        /// the shell's app folder, plus any Start-menu shortcut that the shell list did not return.
        /// </summary>
        public static List<AppEntry> LoadApps()
        {
            var list = new List<AppEntry>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            try
            {
                foreach (var e in ShellApps())
                    if (paths.Add(e.Path)) { names.Add(e.Name); list.Add(e); }
            }
            catch (Exception ex) { Program.Log("APPS", ex); }

            foreach (var e in StartMenuShortcuts())
                if (!names.Contains(e.Name) && paths.Add(e.Path)) { names.Add(e.Name); list.Add(e); }

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        /// <summary>The shell's app folder (shell:AppsFolder): the list the Start menu shows under "All apps".</summary>
        static List<AppEntry> ShellApps()
        {
            var res = new List<AppEntry>();
            Type shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return res;
            object shell = Activator.CreateInstance(shellType);
            object items = Call(Call(shell, "NameSpace", "shell:AppsFolder"), "Items");
            int count = Convert.ToInt32(Get(items, "Count"));
            for (int i = 0; i < count; i++)
            {
                try
                {
                    object item = Call(items, "Item", i);
                    string name = Get(item, "Name") as string;
                    string path = Get(item, "Path") as string;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path) || IsJunk(name)) continue;
                    res.Add(new AppEntry { Name = name, Path = path });
                }
                catch { }   // one broken entry must not hide the rest
            }
            return res;
        }

        /// <summary>Late-bound COM method call (no extra assembly references needed).</summary>
        static object Call(object target, string method, params object[] args)
        {
            return target.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, target, args);
        }

        /// <summary>Late-bound COM property read.</summary>
        static object Get(object target, string property)
        {
            return target.GetType().InvokeMember(property, BindingFlags.GetProperty, null, target, null);
        }

        static bool IsJunk(string name)
        {
            return name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("удален", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("деинсталл", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Shortcuts from the Start menu (all users + current user).</summary>
        static List<AppEntry> StartMenuShortcuts()
        {
            var list = new List<AppEntry>();
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            };
            foreach (var root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                string[] files;
                try { files = Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories); }
                catch { continue; }
                foreach (var f in files)
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (!IsJunk(name)) list.Add(new AppEntry { Name = name, Path = f });
                }
            }
            return list;
        }

        /// <summary>Visible top-level app windows, one per process (the same kind of windows the taskbar shows).</summary>
        public static List<WinEntry> ListRunning(IntPtr self)
        {
            var res = new List<WinEntry>();
            var pids = new HashSet<uint>();
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (h == self || !Native.IsWindowVisible(h) || Native.IsCloaked(h)) return true;
                if (GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;          // owned = dialogs and helpers
                if ((Native.GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true;
                int len = GetWindowTextLength(h);
                if (len <= 0) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(h, sb, sb.Capacity);
                string title = sb.ToString();
                string cls = Native.ClassOf(h);
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return true;
                if (cls.StartsWith("Default IME", StringComparison.Ordinal) || cls == "MSCTFIME UI") return true;
                if (cls == "Windows.UI.Core.CoreWindow" && (title == "Start" || title == "Пуск" || title == "Search" ||
                    title == "Поиск" || title.StartsWith("Windows Input", StringComparison.OrdinalIgnoreCase) ||
                    title.StartsWith("Microsoft Text Input", StringComparison.OrdinalIgnoreCase))) return true;
                if (title == "Program Manager") return true;

                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == 0 || !pids.Add(pid)) return true;
                string exe = ProcessPath(pid);
                // Steam's web helper has windows of its own, but it is not an app the user opened
                if (exe != null && exe.EndsWith("steamwebhelper.exe", StringComparison.OrdinalIgnoreCase)) return true;
                res.Add(new WinEntry { H = h, Title = title, Path = exe });
                return true;
            }, IntPtr.Zero);
            return res;
        }

        internal static string ProcessPath(uint pid)
        {
            IntPtr p = OpenProcess(PROCESS_QUERY_LIMITED, false, pid);
            if (p == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(p, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(p); }
        }

        /// <summary>A window the user switches to: titled, not owned by another window, not a tool window. Shown or hidden.</summary>
        static bool IsSwitchable(IntPtr h)
        {
            if (GetWindow(h, GW_OWNER) != IntPtr.Zero) return false;
            if ((Native.GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return false;
            return GetWindowTextLength(h) > 0;
        }

        /// <summary>A hidden window counts only if it is big enough to be a main window: helper windows are tiny.</summary>
        static bool IsMainSized(IntPtr h)
        {
            Native.RECT r;
            if (!Native.GetWindowRect(h, out r)) return false;
            return r.Right - r.Left >= 200 && r.Bottom - r.Top >= 120;
        }

        /// <summary>Full paths of the programs that have a window to switch to: shown, or hidden in the tray as a main window.</summary>
        public static HashSet<string> PathsWithWindows()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pathOf = new Dictionary<uint, string>();
            uint self;
            using (var me = Process.GetCurrentProcess()) self = (uint)me.Id;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                // Read in the background, so this must not wait on another thread's message loop: our own windows belong
                // to the UI thread (.NET keeps a helper window there too), and a window that does not respond would stall
                // the read. Both are skipped before any title is asked for.
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == 0 || pid == self || IsHungAppWindow(h)) return true;
                if (!IsSwitchable(h) || (!Native.IsWindowVisible(h) && !IsMainSized(h))) return true;
                string path;
                if (!pathOf.TryGetValue(pid, out path)) { path = ProcessPath(pid); pathOf[pid] = path; }
                if (path != null) set.Add(path);
                return true;
            }, IntPtr.Zero);
            return set;
        }

        /// <summary>
        /// The window to bring up for a program: its visible window, or else the main window it keeps hidden while it
        /// lives in the tray. Zero when the program has no such window.
        /// </summary>
        public static IntPtr WindowOf(string exe)
        {
            IntPtr visible = IntPtr.Zero, hidden = IntPtr.Zero;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!IsSwitchable(h)) return true;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == 0 || !string.Equals(ProcessPath(pid), exe, StringComparison.OrdinalIgnoreCase)) return true;
                if (Native.IsWindowVisible(h)) { visible = h; return false; }
                if (hidden == IntPtr.Zero && IsMainSized(h)) hidden = h;
                return true;
            }, IntPtr.Zero);
            return visible != IntPtr.Zero ? visible : hidden;
        }

        /// <summary>Brings a program's window up: shows it if it was hidden in the tray, restores it if it is minimized.</summary>
        public static void ShowFromTray(IntPtr h)
        {
            if (!Native.IsWindowVisible(h)) ShowWindow(h, SW_SHOW);
            if (Native.IsIconic(h)) ShowWindow(h, SW_RESTORE);
            Native.ActivateWindow(h);
        }

        /// <summary>Asks the program's windows to close, as their close buttons do. Returns how many were asked.</summary>
        public static int CloseWindowsOf(string exe)
        {
            int asked = 0;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!IsSwitchable(h) || (!Native.IsWindowVisible(h) && !IsMainSized(h))) return true;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == 0 || !string.Equals(ProcessPath(pid), exe, StringComparison.OrdinalIgnoreCase)) return true;
                PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                asked++;
                return true;
            }, IntPtr.Zero);
            return asked;
        }

        public static void Activate(IntPtr h)
        {
            if (Native.IsIconic(h)) ShowWindow(h, SW_RESTORE);
            SetForegroundWindow(h);
        }

        // ---------------- icons ----------------

        static readonly Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> iconAsked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> iconQueue = new Queue<string>();
        static bool iconWorkerRunning;

        /// <summary>
        /// The icon of an app (exe, shortcut, Store or AppUserModelID app), or null while it is being read.
        /// Icons are read on a background STA thread, so drawing the menu never waits for the disk or the shell.
        /// </summary>
        public static Bitmap IconFor(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            lock (gate)
            {
                Bitmap b;
                if (iconCache.TryGetValue(path, out b)) return b;
                if (iconAsked.Add(path)) iconQueue.Enqueue(path);
                if (!iconWorkerRunning)
                {
                    iconWorkerRunning = true;
                    var t = new System.Threading.Thread(IconWorker);
                    t.IsBackground = true;
                    t.SetApartmentState(System.Threading.ApartmentState.STA);
                    t.Start();
                }
            }
            return null;
        }

        static void IconWorker()
        {
            while (true)
            {
                string path;
                lock (gate)
                {
                    if (iconQueue.Count == 0) { iconWorkerRunning = false; return; }
                    path = iconQueue.Dequeue();
                }
                Bitmap b = null;
                try { b = ReadIcon(path); }
                catch (Exception ex) { Program.Log("ICON", ex); }
                lock (gate) iconCache[path] = b;   // a failed read is remembered too, so it is not retried every frame
            }
        }

        static Bitmap ReadIcon(string path)
        {
            if (File.Exists(path))
            {
                using (var ico = Icon.ExtractAssociatedIcon(path)) return ico == null ? null : ico.ToBitmap();
            }
            if (Directory.Exists(path)) return null;
            return ShellIcons.Get(path, 32);
        }

        /// <summary>Opens a file (classic app, shortcut, document) or a shell app (Store app, Settings) by its path or AppUserModelID.</summary>
        public static void Launch(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                // files and links such as steam://rungameid/570 open directly; anything else is a Store or AppUserModelID app
                bool direct = File.Exists(path) || Directory.Exists(path) || path.IndexOf("://", StringComparison.Ordinal) > 0;
                Process.Start(new ProcessStartInfo(direct ? path : "shell:AppsFolder\\" + path) { UseShellExecute = true });
            }
            catch (Exception ex) { Program.Log("LAUNCH", ex); }
        }
    }
}
