using System;
using System.Diagnostics;

namespace FusionDesk
{
    /// <summary>Start-menu style actions: opening folders, settings and files, and the power options.</summary>
    static class Quick
    {
        public static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception ex) { Program.Log("OPEN", ex); }
        }

        /// <summary>Opens a known folder by its shell name, for example "Downloads" or "Personal" (Documents).</summary>
        public static void Folder(string shellName) { Open("shell:" + shellName); }

        public static void Sleep() { Hidden("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0"); }
        public static void Restart() { Hidden("shutdown.exe", "/r /t 0"); }
        public static void Shutdown() { Hidden("shutdown.exe", "/s /t 0"); }
        public static void Lock() { Hidden("rundll32.exe", "user32.dll,LockWorkStation"); }
        public static void SignOut() { Hidden("shutdown.exe", "/l"); }

        static void Hidden(string file, string args)
        {
            try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true }); }
            catch (Exception ex) { Program.Log("POWER", ex); }
        }
    }
}
