using System;
using System.IO;
using System.Windows.Forms;

namespace FusionDeskSetup
{
    /// <summary>
    /// Installs FusionDesk for the current user: downloads the program archive from GitHub, checks it against the SHA-256
    /// built into this file, copies the program, writes the default look (when there are no settings yet), copies the
    /// user's own files from a "profile" folder next to this file, and sets up the start with Windows.
    /// Shows a window; with /silent it runs without one and reports through the exit code and the log file.
    /// </summary>
    static class Program
    {
        /// <summary>The trail of every run: a text file in the temp folder.</summary>
        public static string LogPath
        {
            get { return Path.Combine(Path.GetTempPath(), "FusionDeskSetup.log"); }
        }

        [STAThread]
        static int Main(string[] args)
        {
            Options options = Options.Parse(args);
            if (options.Silent)
            {
                return new Installer(options, Say).Run();
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new SetupForm(options);
            Application.Run(form);
            return form.ExitCode;
        }

        /// <summary>Writes one step to the log file.</summary>
        public static void Say(string text)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine); }
            catch (Exception) { }
        }
    }

    /// <summary>The switches. Without them the window opens with the defaults; the others are for tests and scripts.</summary>
    sealed class Options
    {
        public bool Silent;         // no window
        public bool NoAutostart;    // do not register the logon and watchdog tasks
        public bool NoLaunch;       // do not start FusionDesk at the end
        public string Dir;          // the folder of FusionDesk.exe
        public string SettingsDir;  // the folder of settings.ini and the pictures
        public string ZipFile;      // an archive on this computer instead of the download
        public string Url;          // the download address
        public string ProfileDir;   // the user's own files

        public static Options Parse(string[] args)
        {
            var o = new Options();
            o.Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionDesk");
            o.SettingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FusionDesk");
            o.Url = Embedded.Url;
            o.ProfileDir = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "profile");
            foreach (string arg in args)
            {
                string text = arg.Trim();
                string low = text.ToLowerInvariant();
                if (low == "/silent") o.Silent = true;
                else if (low == "/noautostart") o.NoAutostart = true;
                else if (low == "/nolaunch") o.NoLaunch = true;
                else if (low.StartsWith("/dir:")) o.Dir = Path.GetFullPath(text.Substring(5));
                else if (low.StartsWith("/settings:")) o.SettingsDir = Path.GetFullPath(text.Substring(10));
                else if (low.StartsWith("/zip:")) o.ZipFile = Path.GetFullPath(text.Substring(5));
                else if (low.StartsWith("/url:")) o.Url = text.Substring(5);
                else if (low.StartsWith("/profile:")) o.ProfileDir = Path.GetFullPath(text.Substring(9));
            }
            return o;
        }
    }
}
