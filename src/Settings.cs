using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace FusionDesk
{
    class Settings
    {
        /// <summary>The fewest settings a file may have and still count as complete: the program keeps about twenty.</summary>
        public const int MinKeys = 8;

        readonly Dictionary<string, string> values = new Dictionary<string, string>();
        readonly string path;
        readonly string backupDir;

        Settings(string path, string backupDir) { this.path = path; this.backupDir = backupDir; }

        /// <summary>Only the tests set these: a folder for the settings and for their copies in place of the user's own. Null in the program.</summary>
        public static string DirOverride = null, BackupDirOverride = null;

        public static string Dir
        {
            get { return DirOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FusionDesk"); }
        }

        /// <summary>
        /// The copies of settings.ini and of the photos. They sit in the local profile, outside the settings folder, so they
        /// survive the loss of that folder.
        /// </summary>
        public static string BackupDir
        {
            get { return BackupDirOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionDesk", "backup"); }
        }

        /// <summary>The folder of the copies this object keeps.</summary>
        public string BackupFolder { get { return backupDir; } }

        /// <summary>The number of settings.</summary>
        public int Count { get { return values.Count; } }

        /// <summary>The settings came back from the copy: the folder had lost the file, or had cut it down.</summary>
        public bool Restored { get; private set; }

        /// <summary>Fewer settings than a complete file has: the program runs on its defaults.</summary>
        public bool UsedDefaults { get; private set; }

        public static Settings Load()
        {
            return Load(Dir, BackupDir);
        }

        /// <summary>
        /// Reads dir\settings.ini. When the file is missing, or has fewer settings than its copy in backupDir, the copy takes
        /// its place. The photos that the settings name come back from their copies in the same way.
        /// </summary>
        public static Settings Load(string dir, string backupDir)
        {
            string file = Path.Combine(dir, "settings.ini");
            string copy = Path.Combine(backupDir, "settings.ini");
            var s = new Settings(file, backupDir);
            int have = s.ReadFile(file);
            int kept = CountSettings(copy);
            if (kept >= MinKeys && kept > have)
            {
                s.values.Clear();
                s.ReadFile(copy);
                try { Directory.CreateDirectory(dir); File.Copy(copy, file, true); } catch { }
                s.Restored = true;
            }
            foreach (var pair in s.values)
            {
                if (!pair.Key.EndsWith(".photo", StringComparison.Ordinal) || pair.Value.Length == 0) continue;
                string photo = Path.Combine(dir, pair.Value), saved = Path.Combine(backupDir, pair.Value);
                try
                {
                    if (!File.Exists(photo) && File.Exists(saved)) File.Copy(saved, photo, true);   // lost: back from the copy
                    else if (File.Exists(photo) && !File.Exists(saved))                             // no copy yet: make it now
                    {
                        Directory.CreateDirectory(backupDir);
                        File.Copy(photo, saved, true);
                    }
                }
                catch { }
            }
            s.UsedDefaults = s.values.Count < MinKeys;
            if (!s.UsedDefaults && !s.Restored) s.KeepCopy(s.values.Count);   // a complete file gets its copy from the first start
            return s;
        }

        /// <summary>The number of settings in a file: 0 when the file is missing or cannot be read.</summary>
        static int CountSettings(string file)
        {
            return new Settings(file, null).ReadFile(file);
        }

        /// <summary>Reads the settings of a file into this object, and returns how many it holds.</summary>
        int ReadFile(string file)
        {
            try
            {
                if (File.Exists(file))
                {
                    foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i <= 0 || line.StartsWith("#")) continue;
                        values[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
                }
            }
            catch { }
            return values.Count;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var sb = new StringBuilder("# FusionDesk settings\r\n");
                var keys = new List<string>(values.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (var k in keys) sb.Append(k).Append('=').Append(values[k]).Append("\r\n");
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
                KeepCopy(keys.Count);
            }
            catch { }
        }

        /// <summary>A complete file is copied to the backup folder too. A smaller file never replaces a bigger copy.</summary>
        void KeepCopy(int count)
        {
            if (count < MinKeys || string.IsNullOrEmpty(backupDir)) return;
            string copy = Path.Combine(backupDir, "settings.ini");
            if (CountSettings(copy) > count) return;
            Directory.CreateDirectory(backupDir);
            File.Copy(path, copy, true);
        }

        public string Get(string key, string def)
        {
            string v;
            return values.TryGetValue(key, out v) ? v : def;
        }

        /// <summary>Goes up with every change, so a reader can keep a parsed value until it changes.</summary>
        public int Version { get; private set; }

        public void Set(string key, string value) { values[key] = value; Version++; Save(); }

        /// <summary>Sets a value without writing the file: for values that change many times a second (a slider drag). Call Save() when done.</summary>
        public void Put(string key, string value) { values[key] = value; Version++; }

        public void PutInt(string key, int v) { Put(key, v.ToString(CultureInfo.InvariantCulture)); }

        public bool GetBool(string key, bool def) { return Get(key, def ? "1" : "0") == "1"; }
        public void SetBool(string key, bool v) { Set(key, v ? "1" : "0"); }

        public int GetInt(string key, int def)
        {
            int r;
            return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : def;
        }
        public void SetInt(string key, int v) { Set(key, v.ToString(CultureInfo.InvariantCulture)); }

        public Color GetColor(string key, Color def)
        {
            string v = Get(key, "").TrimStart('#');
            int r;
            if (v.Length == 8 && int.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r))
                return Color.FromArgb(r);
            return def;
        }
        public void SetColor(string key, Color c) { Set(key, "#" + c.ToArgb().ToString("X8")); }

        /// <summary>The colour without writing the file: for a drag. Call Save() when done.</summary>
        public void PutColor(string key, Color c) { Put(key, "#" + c.ToArgb().ToString("X8")); }
    }
}
