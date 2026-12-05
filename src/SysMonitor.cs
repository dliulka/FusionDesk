using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Windows.Forms;

namespace FusionDesk
{
    /// <summary>Samples CPU / RAM / network once per second (shared by widgets and the island).</summary>
    static class SysMonitor
    {
        public const int HistoryLength = 60;

        public static float Cpu, MemPct;
        public static double MemUsedGb, MemTotalGb, Down, Up;
        public static readonly List<float> CpuHist = new List<float>();
        public static readonly List<float> DownHist = new List<float>();
        public static readonly List<float> UpHist = new List<float>();

        static long pIdle, pKernel, pUser;
        static long pRx = -1, pTx = -1;
        static DateTime pTime;

        public static void Update()
        {
            // CPU
            long idle, kernel, user;
            if (Native.GetSystemTimes(out idle, out kernel, out user))
            {
                long di = idle - pIdle, dk = kernel - pKernel, du = user - pUser;
                long total = dk + du;
                if (pKernel != 0 && total > 0) Cpu = Math.Max(0, Math.Min(100, (total - di) * 100f / total));
                pIdle = idle; pKernel = kernel; pUser = user;
            }
            Push(CpuHist, Cpu);

            // RAM
            var m = new Native.MEMORYSTATUSEX();
            if (Native.GlobalMemoryStatusEx(m))
            {
                MemTotalGb = m.ullTotalPhys / 1073741824.0;
                MemUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                MemPct = m.dwMemoryLoad;
            }

            // Network
            long rx = 0, tx = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    try
                    {
                        var st = ni.GetIPStatistics();
                        rx += st.BytesReceived; tx += st.BytesSent;
                    }
                    catch { }
                }
            }
            catch { }
            var now = DateTime.UtcNow;
            if (pRx >= 0)
            {
                double sec = Math.Max(0.2, (now - pTime).TotalSeconds);
                Down = Math.Max(0, (rx - pRx) / sec);
                Up = Math.Max(0, (tx - pTx) / sec);
            }
            pRx = rx; pTx = tx; pTime = now;
            Push(DownHist, (float)Down);
            Push(UpHist, (float)Up);
        }

        static void Push(List<float> l, float v)
        {
            l.Add(v);
            while (l.Count > HistoryLength) l.RemoveAt(0);
        }

        public static float Max(List<float> l, float floor)
        {
            float m = floor;
            foreach (var v in l) if (v > m) m = v;
            return m;
        }

        /// <summary>Battery percent, or -1 when there is no battery.</summary>
        public static int Battery(out bool charging)
        {
            var ps = SystemInformation.PowerStatus;
            charging = ps.PowerLineStatus == PowerLineStatus.Online;
            if ((ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0 ||
                ps.BatteryChargeStatus == BatteryChargeStatus.Unknown) return -1;
            return (int)Math.Round(ps.BatteryLifePercent * 100);
        }
    }
}
