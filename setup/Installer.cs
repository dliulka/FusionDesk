using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;

namespace FusionDeskSetup
{
    /// <summary>
    /// The steps of an install. A step that fails stops the setup, and the steps after it do not run. Exit codes:
    /// 0 done, 1 download failed, 2 checksum does not match, 3 archive is broken, 4 a file could not be written, 5 other.
    /// </summary>
    sealed class Installer
    {
        sealed class Failure : Exception
        {
            public readonly int Code;

            public Failure(int code, string message) : base(message)
            {
                Code = code;
            }
        }

        readonly Options opt;
        readonly Action<string> say;

        public Installer(Options options, Action<string> say)
        {
            opt = options;
            this.say = say;
        }

        string TargetExe
        {
            get { return Path.Combine(opt.Dir, "FusionDesk.exe"); }
        }

        /// <summary>Runs the install and returns its exit code.</summary>
        public int Run()
        {
            string staging = Path.Combine(Path.GetTempPath(), "FusionDeskSetup-" + Guid.NewGuid().ToString("N"));
            try
            {
                say("Installing: the program to " + opt.Dir + ", settings to " + opt.SettingsDir);
                Directory.CreateDirectory(staging);
                CloseOldCopy();
                string zip = GetArchive(staging);
                CheckArchive(zip);
                string content = Path.Combine(staging, "content");
                Unpack(zip, content);
                InstallProgram(content);
                WriteSettings(content);
                CopyProfile();
                if (!opt.NoAutostart) SetAutostart();
                if (!opt.NoLaunch) Launch();
                say("Done: FusionDesk is installed in " + opt.Dir);
                return 0;
            }
            catch (Failure f)
            {
                say("Error: " + f.Message);
                return f.Code;
            }
            catch (Exception ex)
            {
                say("Error: " + ex.Message);
                return 5;
            }
            finally
            {
                try { Directory.Delete(staging, true); } catch (Exception) { }
            }
        }

        /// <summary>Closes the copy that runs from the install folder, so that its file can be replaced. Other copies are not touched.</summary>
        void CloseOldCopy()
        {
            foreach (Process p in Process.GetProcessesByName("FusionDesk"))
            {
                try
                {
                    if (!string.Equals(p.MainModule.FileName, TargetExe, StringComparison.OrdinalIgnoreCase)) continue;
                    say("Closing the running FusionDesk from the install folder");
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch (Exception) { }
            }
        }

        string GetArchive(string staging)
        {
            if (!string.IsNullOrEmpty(opt.ZipFile))
            {
                if (!File.Exists(opt.ZipFile)) throw new Failure(1, "file not found: " + opt.ZipFile);
                say("Using the archive on this computer: " + opt.ZipFile);
                return opt.ZipFile;
            }
            string zip = Path.Combine(staging, "FusionDesk.zip");
            say("Downloading FusionDesk: " + opt.Url);
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                using (var web = new WebClient())
                {
                    web.Headers[HttpRequestHeader.UserAgent] = "FusionDeskSetup";
                    web.DownloadFile(opt.Url, zip);
                }
            }
            catch (Exception ex)
            {
                throw new Failure(1, "could not download the archive (" + ex.Message + "). Check your internet connection and the download address.");
            }
            return zip;
        }

        void CheckArchive(string zip)
        {
            string hash;
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(zip))
            {
                hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            }
            if (!string.Equals(hash, Embedded.ZipSha256, StringComparison.OrdinalIgnoreCase))
                throw new Failure(2, "the archive does not match the expected checksum (SHA-256). The installation was stopped and nothing was written to disk.");
            say("Checksum matches");
        }

        void Unpack(string zip, string content)
        {
            try
            {
                System.IO.Compression.ZipFile.ExtractToDirectory(zip, content);
            }
            catch (Exception ex)
            {
                throw new Failure(3, "could not unpack the archive (" + ex.Message + ")");
            }
            if (!File.Exists(Path.Combine(content, "FusionDesk.exe")) || !File.Exists(Path.Combine(content, "settings-template.ini")))
                throw new Failure(3, "the archive does not contain the required files");
        }

        void InstallProgram(string content)
        {
            try
            {
                Directory.CreateDirectory(opt.Dir);
                File.Copy(Path.Combine(content, "FusionDesk.exe"), TargetExe, true);
            }
            catch (Exception ex)
            {
                throw new Failure(4, "could not write " + TargetExe + " (" + ex.Message + "). Close FusionDesk and run the installer again.");
            }
            say("Program written: " + TargetExe);
        }

        /// <summary>The default look is written only when there are no settings yet: an existing settings file is never overwritten.</summary>
        void WriteSettings(string content)
        {
            string ini = Path.Combine(opt.SettingsDir, "settings.ini");
            try
            {
                Directory.CreateDirectory(opt.SettingsDir);
                if (File.Exists(ini))
                {
                    say("Settings already exist; keeping them as they are");
                    return;
                }
                File.Copy(Path.Combine(content, "settings-template.ini"), ini, false);
            }
            catch (Exception ex)
            {
                throw new Failure(4, "could not write the settings to " + ini + " (" + ex.Message + ")");
            }
            say("Default look written: " + ini);
        }

        /// <summary>
        /// The user's own files (settings, pinned apps, photos) from the profile folder next to the setup. They are not on
        /// GitHub: the folder is carried to the computer by hand, and its settings win over the default look.
        /// </summary>
        void CopyProfile()
        {
            if (!Directory.Exists(opt.ProfileDir)) return;
            int copied = 0;
            foreach (string file in Directory.GetFiles(opt.ProfileDir))
            {
                string name = Path.GetFileName(file);
                bool own = string.Equals(name, "settings.ini", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "pinned.txt", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("bg-", StringComparison.OrdinalIgnoreCase);
                if (!own) continue;
                try
                {
                    File.Copy(file, Path.Combine(opt.SettingsDir, name), true);
                    copied++;
                }
                catch (Exception ex)
                {
                    throw new Failure(4, "could not copy " + name + " (" + ex.Message + ")");
                }
            }
            say("Personal files from the profile folder: " + copied);
        }

        void SetAutostart()
        {
            bool ok = Autostart.Register(TargetExe, "FusionDesk", "FusionDesk watchdog", say);
            say(ok ? "Start with Windows is turned on" : "Start with Windows could not be set up: turn it on in the FusionDesk menu");
        }

        void Launch()
        {
            try
            {
                Process.Start(new ProcessStartInfo(TargetExe) { WorkingDirectory = opt.Dir, UseShellExecute = true });
                say("FusionDesk started");
            }
            catch (Exception ex)
            {
                say("Could not start FusionDesk: " + ex.Message);
            }
        }
    }
}
