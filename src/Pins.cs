using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace FusionDesk
{
    /// <summary>Apps pinned to the top of the island's start menu. Saved as "name&lt;TAB&gt;path" lines in %APPDATA%\FusionDesk\pinned.txt.</summary>
    static class Pins
    {
        static readonly object gate = new object();
        static List<AppEntry> list;   // stays null until pinned.txt exists or the defaults are chosen

        static string FilePath { get { return Path.Combine(Settings.Dir, "pinned.txt"); } }

        public static List<AppEntry> All()
        {
            lock (gate)
            {
                if (list == null && File.Exists(FilePath)) list = Load();
                return list == null ? new List<AppEntry>() : new List<AppEntry>(list);
            }
        }

        public static bool IsPinned(string path)
        {
            lock (gate)
            {
                if (list == null && File.Exists(FilePath)) list = Load();
                return list != null && list.Exists(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
            }
        }

        public static void Toggle(AppEntry app)
        {
            lock (gate)
            {
                if (list == null) list = File.Exists(FilePath) ? Load() : new List<AppEntry>();
                int i = list.FindIndex(e => string.Equals(e.Path, app.Path, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) list.RemoveAt(i);
                else list.Add(new AppEntry { Name = app.Name, Path = app.Path });
                Save();
            }
        }

        /// <summary>Runs once the app list is known. With no pinned.txt yet, pins the apps the user launches most.</summary>
        public static void EnsureDefaults(List<AppEntry> apps)
        {
            lock (gate)
            {
                if (File.Exists(FilePath))
                {
                    if (list == null) list = Load();
                    return;
                }
                list = UsageRanking.Top(apps, 8);
                Save();
            }
        }

        static List<AppEntry> Load()
        {
            var res = new List<AppEntry>();
            try
            {
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int t = line.IndexOf('\t');
                    if (t <= 0 || t >= line.Length - 1) continue;
                    res.Add(new AppEntry { Name = line.Substring(0, t), Path = line.Substring(t + 1) });
                }
            }
            catch (Exception ex) { Program.Log("PINS", ex); }
            return res;
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                var sb = new StringBuilder();
                foreach (var e in list)
                    sb.Append(e.Name.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')).Append('\t').Append(e.Path).Append("\r\n");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) { Program.Log("PINS", ex); }
        }
    }

    /// <summary>Apps ranked by how often they were launched (Windows UserAssist), plus apps that are open right now.</summary>
    static class UsageRanking
    {
        public static List<AppEntry> Top(List<AppEntry> apps, int max)
        {
            var score = new Dictionary<AppEntry, int>();
            foreach (var kv in Runs())
            {
                AppEntry app = Match(apps, kv.Key);
                if (app != null) Add(score, app, kv.Value);
            }
            foreach (var w in AppMenu.ListRunning(IntPtr.Zero))
            {
                foreach (var a in apps)
                {
                    if (string.Equals(a.Path, w.Path, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a.Name, w.Title, StringComparison.OrdinalIgnoreCase))
                    {
                        Add(score, a, 10);
                        break;
                    }
                }
            }

            var ranked = new List<KeyValuePair<AppEntry, int>>(score);
            ranked.Sort((x, y) => y.Value.CompareTo(x.Value));
            var res = new List<AppEntry>();
            foreach (var kv in ranked)
            {
                if (res.Count >= max) break;
                if (Skip(kv.Key.Name)) continue;
                res.Add(new AppEntry { Name = kv.Key.Name, Path = kv.Key.Path });
            }
            return res;
        }

        static void Add(Dictionary<AppEntry, int> score, AppEntry app, int value)
        {
            int s;
            score.TryGetValue(app, out s);
            score[app] = s + value;
        }

        /// <summary>Background helpers and the Xbox overlay are not useful as pinned apps.</summary>
        static bool Skip(string name)
        {
            string n = name ?? "";
            return n.IndexOf("Game Bar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("Helper", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("Explorer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>UserAssist entries: value name (ROT13 of the app's path, shortcut or AppUserModelID) and launch count.</summary>
        static List<KeyValuePair<string, int>> Runs()
        {
            var res = new List<KeyValuePair<string, int>>();
            using (var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist"))
            {
                if (root == null) return res;
                foreach (var guid in root.GetSubKeyNames())
                {
                    using (var k = root.OpenSubKey(guid + @"\Count"))
                    {
                        if (k == null) continue;
                        foreach (var raw in k.GetValueNames())
                        {
                            var data = k.GetValue(raw) as byte[];
                            if (data == null || data.Length < 72) continue;   // Windows 7+ record: run count at offset 4
                            string name = Rot13(raw);
                            if (name.IndexOf("UEME_", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            res.Add(new KeyValuePair<string, int>(name, BitConverter.ToInt32(data, 4)));
                        }
                    }
                }
            }
            return res;
        }

        /// <summary>Shortcut entries match by display name, everything else by path or AppUserModelID.</summary>
        static AppEntry Match(List<AppEntry> apps, string key)
        {
            if (key.IndexOf('\\') >= 0 && key.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                string name = Path.GetFileNameWithoutExtension(key);
                foreach (var a in apps)
                    if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) return a;
                return null;
            }
            foreach (var a in apps)
                if (string.Equals(a.Path, key, StringComparison.OrdinalIgnoreCase)) return a;
            // a classic app started from its exe: match the app name, e.g. "Telegram" for Telegram.exe
            if (key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                string exeName = Path.GetFileNameWithoutExtension(key);
                foreach (var a in apps)
                    if (string.Equals(a.Name, exeName, StringComparison.OrdinalIgnoreCase)) return a;
            }
            return null;
        }

        static string Rot13(string s)
        {
            var c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++)
            {
                char ch = c[i];
                if (ch >= 'a' && ch <= 'z') c[i] = (char)('a' + (ch - 'a' + 13) % 26);
                else if (ch >= 'A' && ch <= 'Z') c[i] = (char)('A' + (ch - 'A' + 13) % 26);
            }
            return new string(c);
        }
    }
}
