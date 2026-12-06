using System;
using System.Runtime.InteropServices;
using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;

namespace FusionDesk
{
    /// <summary>
    /// The charge of a SteelSeries Arctis Nova 5 (or 5X) headset, asked from its base station over USB HID. The request is an
    /// output report: report ID 00, then b0. The reply is an input report that starts with the report ID and then b0:
    /// byte 2 is 2 when the headset is off, byte 4 is the charge in percent, byte 5 is 1 while it charges. The layout is the
    /// one HeadsetControl uses for these base stations; it is read on the vendor interface (usage page FFC0, usage 1).
    /// </summary>
    static class SteelSeriesBattery
    {
        const ushort VendorId = 0x1038;
        const ushort Nova5 = 0x2232, Nova5X = 0x2253;      // the base stations of the Nova 5 and the Nova 5X

        const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
        const uint ShareReadWrite = 0x3, OpenExisting = 3, FileFlagOverlapped = 0x40000000;
        const int ErrorIoPending = 997;
        const int ReportLength = 65;                        // the output and input reports of these base stations
        const int TimeoutMs = 1500;

        [StructLayout(LayoutKind.Sequential)]
        struct OVERLAPPED
        {
            public IntPtr Internal, InternalHigh;
            public uint Offset, OffsetHigh;
            public IntPtr hEvent;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateEventW(IntPtr sec, bool manual, bool initial, IntPtr name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(IntPtr h, byte[] buf, uint n, out uint read, ref OVERLAPPED ov);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(IntPtr h, byte[] buf, uint n, out uint written, ref OVERLAPPED ov);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetOverlappedResult(IntPtr h, ref OVERLAPPED ov, out uint transferred, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CancelIo(IntPtr h);

        /// <summary>One reading: the headset's name, its charge in percent, and whether it charges.</summary>
        public sealed class Reading
        {
            public string Name;
            public int Percent;
            public bool Charging;
        }

        /// <summary>The headset's charge, or null when no base station is connected, the headset is off, or it does not answer.</summary>
        public static Reading Read()
        {
            string path, name;
            if (!FindBaseStation(out path, out name)) return null;
            IntPtr h = CreateFileW(path, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, FileFlagOverlapped, IntPtr.Zero);
            if (h == new IntPtr(-1)) return null;
            try { return Ask(h, name); }
            finally { CloseHandle(h); }
        }

        /// <summary>The vendor interface of the first base station found; its path is what CreateFile opens.</summary>
        static bool FindBaseStation(out string path, out string name)
        {
            path = null;
            name = null;
            var infos = DeviceBatteries.Await(DeviceInformation.FindAllAsync(HidDevice.GetDeviceSelector(0xFFC0, 0x0001)), 10);
            foreach (var info in infos)
            {
                if (info.Id.IndexOf("VID_" + VendorId.ToString("X4") + "&PID_" + Nova5.ToString("X4"), StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    path = info.Id;
                    name = "Arctis Nova 5";
                    return true;
                }
                if (info.Id.IndexOf("VID_" + VendorId.ToString("X4") + "&PID_" + Nova5X.ToString("X4"), StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    path = info.Id;
                    name = "Arctis Nova 5X";
                    return true;
                }
            }
            return false;
        }

        /// <summary>Sends the request and waits for the reply that starts with b0.</summary>
        static Reading Ask(IntPtr h, string name)
        {
            IntPtr ev = CreateEventW(IntPtr.Zero, false, false, IntPtr.Zero);
            try
            {
                var request = new byte[ReportLength];
                request[1] = 0xB0;
                var wov = new OVERLAPPED { hEvent = ev };
                uint written;
                if (!WriteFile(h, request, (uint)request.Length, out written, ref wov))
                {
                    if (Marshal.GetLastWin32Error() != ErrorIoPending) return null;
                    if (WaitForSingleObject(ev, TimeoutMs) != 0) { CancelIo(h); return null; }
                    if (!GetOverlappedResult(h, ref wov, out written, false)) return null;
                }

                var until = DateTime.UtcNow.AddMilliseconds(TimeoutMs);
                while (DateTime.UtcNow < until)
                {
                    var reply = new byte[ReportLength];
                    var rov = new OVERLAPPED { hEvent = ev };
                    uint got;
                    if (!ReadFile(h, reply, (uint)reply.Length, out got, ref rov))
                    {
                        if (Marshal.GetLastWin32Error() != ErrorIoPending) return null;
                        uint wait = (uint)Math.Max(1, Math.Min(300, (until - DateTime.UtcNow).TotalMilliseconds));
                        if (WaitForSingleObject(ev, wait) != 0)
                        {
                            CancelIo(h);
                            GetOverlappedResult(h, ref rov, out got, true);
                            continue;
                        }
                        if (!GetOverlappedResult(h, ref rov, out got, false)) continue;
                    }
                    if (got >= 6 && reply[1] == 0xB0) return Parse(reply, name);
                }
                return null;
            }
            finally { CloseHandle(ev); }
        }

        /// <summary>The fields of a status reply; null when the headset is off or the charge is not a percentage.</summary>
        static Reading Parse(byte[] reply, string name)
        {
            if (reply[2] == 0x02) return null;
            int percent = reply[4];
            if (percent > 100) return null;
            return new Reading { Name = name, Percent = percent, Charging = reply[5] == 0x01 };
        }
    }
}
