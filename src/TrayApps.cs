using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using Microsoft.Win32;

namespace FusionDesk
{
    /// <summary>A running program in the start menu's list: its name, its tray icon (may be null) and whether it has a window.</summary>
    class RunningApp
    {
        public string Name, Path;
        public Bitmap Icon;
        public bool Live;   // it has a window, shown or hidden, so a click can bring it up
    }

    /// <summary>
    /// The programs that run with a tray icon. Windows keeps a record of every tray icon under
    /// HKCU\Control Panel\NotifyIconSettings (the program's path and its icon as PNG), so the list is read from there.
    /// Nothing is injected into other programs: a click only brings the program's window up.
    /// </summary>
    static class TrayApps
    {
        const string KeyPath = @"Control Panel\NotifyIconSettings";

        static readonly object gate = new object();
        static List<RunningApp> current = new List<RunningApp>();
        static bool reading, loaded;

        // only the reading thread touches these, and one read runs at a time
        static readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>();
        static readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True once a read has finished (successfully or not).</summary>
        public static bool Loaded
        {
            get { lock (gate) return loaded; }
        }

        /// <summary>The list as of the last finished read. Each read builds a new list, so the one returned is never changed.</summary>
        public static List<RunningApp> Snapshot()
        {
            lock (gate) return current;
        }

        /// <summary>Starts a read on a worker thread. A read that is still running is not started a second time.</summary>
        public static void Refresh()
        {
            lock (gate)
            {
                if (reading) return;
                reading = true;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<RunningApp> list;
                try { list = Read(); }
                catch (Exception ex)
                {
                    Program.Log("TRAY", ex);
                    list = new List<RunningApp>();
                }
                lock (gate)
                {
                    current = list;
                    loaded = true;
                    reading = false;
                }
            });
        }

        static List<RunningApp> Read()
        {
            var result = new List<RunningApp>();
            using (var root = Registry.CurrentUser.OpenSubKey(KeyPath))
            {
                if (root == null) return result;
                var running = RunningPaths();
                var withWindows = AppMenu.PathsWithWindows();
                string self = System.Windows.Forms.Application.ExecutablePath;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string id in root.GetSubKeyNames())
                {
                    using (var k = root.OpenSubKey(id))
                    {
                        if (k == null) continue;
                        string exe = Expand(k.GetValue("ExecutablePath") as string);
                        if (exe == null || !running.Contains(exe) || IsHost(exe)) continue;
                        if (string.Equals(exe, self, StringComparison.OrdinalIgnoreCase)) continue;   // FusionDesk itself
                        if (!seen.Add(exe)) continue;                                                // one row per program
                        result.Add(new RunningApp
                        {
                            Path = exe,
                            Name = NameOf(exe),
                            Icon = IconOf(id, k.GetValue("IconSnapshot") as byte[]),
                            Live = withWindows.Contains(exe)
                        });
                    }
                }
            }
            return result;
        }

        /// <summary>Full paths of the running programs.</summary>
        static HashSet<string> RunningPaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string path = AppMenu.ProcessPath((uint)p.Id);
                    if (path != null) set.Add(path);
                }
                catch { }
                finally { p.Dispose(); }
            }
            return set;
        }

        /// <summary>The shell's own entries (volume, network, clock) and generic hosts are not programs the user started.</summary>
        static bool IsHost(string exe)
        {
            string file = Path.GetFileName(exe);
            return string.Equals(file, "explorer.exe", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(file, "rundll32.exe", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(file, "dllhost.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The registry keeps some paths as {known folder GUID}\rest; this turns them into a full path.</summary>
        static string Expand(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (!raw.StartsWith("{", StringComparison.Ordinal)) return raw;
            int close = raw.IndexOf('}');
            if (close < 0) return null;
            string root = KnownFolder(raw.Substring(0, close + 1));
            if (root == null) return null;
            return Path.Combine(root, raw.Substring(close + 1).TrimStart('\\'));
        }

        static string KnownFolder(string guid)
        {
            switch (guid.ToUpperInvariant())
            {
                case "{6D809377-6AF0-444B-8957-A3773F02200E}": return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                case "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}": return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                case "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}": return Environment.GetFolderPath(Environment.SpecialFolder.System);
                case "{F38BF404-1D43-42F2-9305-67DE0B28FC23}": return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                default: return null;
            }
        }

        /// <summary>The program's short description from its file (e.g. "Discord"), else its file name: tiles have little room.</summary>
        static string NameOf(string exe)
        {
            string name;
            if (names.TryGetValue(exe, out name)) return name;
            name = Path.GetFileNameWithoutExtension(exe);
            try
            {
                string d = (FileVersionInfo.GetVersionInfo(exe).FileDescription ?? "").Trim();
                if (d.Length > 0 && d.Length <= 20) name = d;
            }
            catch { }
            names[exe] = name;
            return name;
        }

        /// <summary>The icon from the PNG Windows keeps for the tray icon; decoded once per registry entry, failures included.</summary>
        static Bitmap IconOf(string id, byte[] png)
        {
            Bitmap b;
            if (icons.TryGetValue(id, out b)) return b;
            b = null;
            if (png != null && png.Length > 8)
            {
                try
                {
                    using (var ms = new MemoryStream(png))
                    using (var img = Image.FromStream(ms))
                        b = new Bitmap(img);
                }
                catch (Exception ex) { Program.Log("TRAY", ex); }
            }
            icons[id] = b;
            return b;
        }
    }
}
