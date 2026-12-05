using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace FusionDesk
{
    /// <summary>
    /// Unread messages of the pinned apps, from their window titles: many messengers write the count into the title, as
    /// "(3) Discord". A rise of the count is a new message. Only the number is read, never a message.
    /// </summary>
    static class Unread
    {
        static readonly Regex CountInTitle = new Regex(@"^\s*[\(\[](\d{1,4})[\)\]]", RegexOptions.CultureInvariant);

        /// <summary>The count each app showed at the last scan, by the app's name.</summary>
        static readonly Dictionary<string, int> last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        delegate bool WindowProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        /// <summary>The count in a window title: "(3) Discord" gives 3, a title without one gives -1.</summary>
        public static int CountOf(string title)
        {
            if (string.IsNullOrEmpty(title)) return -1;
            var m = CountInTitle.Match(title);
            int n;
            return m.Success && int.TryParse(m.Groups[1].Value, out n) ? n : -1;
        }

        /// <summary>
        /// Reads the titles of the windows of the pinned apps. Returns the apps whose count went up since the last call, with the
        /// new count. An app whose windows show no count has 0. The first call only records the counts.
        /// </summary>
        public static List<KeyValuePair<string, int>> Scan(List<AppEntry> pinned)
        {
            // process name -> the app's name: the name without spaces, and the exe name when the pin is a program
            var procs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in pinned)
            {
                if (string.IsNullOrEmpty(a.Name)) continue;
                procs[a.Name.Replace(" ", "")] = a.Name;
                if (a.Path != null && a.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    procs[System.IO.Path.GetFileNameWithoutExtension(a.Path)] = a.Name;
            }

            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // app name -> the highest count of its windows
            var names = new Dictionary<uint, string>();                                // process id -> process name, read once per scan
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                int length = GetWindowTextLength(h);
                if (!IsWindowVisible(h) || length <= 0) return true;
                var title = new StringBuilder(length + 1);
                GetWindowText(h, title, title.Capacity);
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                string proc;
                if (!names.TryGetValue(pid, out proc)) { proc = ProcessName(pid); names[pid] = proc; }
                string app;
                if (proc == null || !procs.TryGetValue(proc, out app)) return true;
                int n = Math.Max(0, CountOf(title.ToString()));
                int old;
                seen[app] = seen.TryGetValue(app, out old) ? Math.Max(old, n) : n;
                return true;
            }, IntPtr.Zero);

            var rises = new List<KeyValuePair<string, int>>();
            foreach (var kv in seen)
            {
                int before;
                if (last.TryGetValue(kv.Key, out before) && kv.Value > before) rises.Add(kv);
                last[kv.Key] = kv.Value;
            }
            return rises;
        }

        /// <summary>The name of a process, or null when it cannot be read.</summary>
        static string ProcessName(uint pid)
        {
            try
            {
                using (var p = Process.GetProcessById((int)pid)) return p.ProcessName;
            }
            catch { return null; }
        }
    }
}
