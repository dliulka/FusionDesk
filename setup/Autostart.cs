using System;
using System.Diagnostics;
using System.IO;
using System.Security;

namespace FusionDeskSetup
{
    /// <summary>
    /// The two scheduled tasks of FusionDesk, written the same way the program writes them from its menu: the logon task
    /// starts it when the user signs in, the watchdog task starts it again every 5 minutes when it is not running.
    /// The program rewrites both at each start, so the copies here only have to exist once.
    /// </summary>
    static class Autostart
    {
        /// <summary>Registers both tasks for this user and this program path. True when Windows accepted both.</summary>
        public static bool Register(string exe, string logonName, string watchdogName, Action<string> say)
        {
            bool logon = Create(logonName, LogonXml, exe, say);
            bool watchdog = Create(watchdogName, WatchdogXml, exe, say);
            return logon && watchdog;
        }

        static bool Create(string name, string template, string exe, Action<string> say)
        {
            string xml = template
                .Replace("{USER}", SecurityElement.Escape(Environment.UserDomainName + "\\" + Environment.UserName))
                .Replace("{EXE}", SecurityElement.Escape(exe))
                .Replace("{DIR}", SecurityElement.Escape(Path.GetDirectoryName(exe)));
            string file = Path.Combine(Path.GetTempPath(), "FusionDeskSetup-task-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(file, xml, System.Text.Encoding.Unicode);   // schtasks reads this UTF-16 file
                int code = RunSchtasks("/create /f /tn \"" + name + "\" /xml \"" + file + "\"");
                say((code == 0 ? "Задача записана: " : "Задача не записалась (код " + code + "): ") + name);
                return code == 0;
            }
            catch (Exception ex)
            {
                say("Задача " + name + ": " + ex.Message);
                return false;
            }
            finally
            {
                try { File.Delete(file); } catch (Exception) { }
            }
        }

        static int RunSchtasks(string args)
        {
            var info = new ProcessStartInfo(Environment.SystemDirectory + "\\schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true };
            using (Process p = Process.Start(info))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        const string LogonXml = @"<?xml version=""1.0"" encoding=""UTF-16""?>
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

        const string WatchdogXml = @"<?xml version=""1.0"" encoding=""UTF-16""?>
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
    }
}
