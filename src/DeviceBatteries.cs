using System;
using System.Collections.Generic;
using System.Threading;
using Windows.Devices.Enumeration;
using Windows.Devices.Power;
using Windows.Foundation;
using Windows.System.Power;

namespace FusionDesk
{
    /// <summary>One device that reports its charge to Windows.</summary>
    class DeviceCharge
    {
        public string Name;
        public int Percent;
        public bool Charging;

        /// <summary>The laptop's own battery. The widget shows it from the power status instead, so the list leaves it out.</summary>
        public bool Laptop;
    }

    /// <summary>
    /// The charges of the devices that Windows reports a battery for, through the WinRT Battery API: Bluetooth and HID devices
    /// and the laptop battery, the SteelSeries Arctis Nova 5 headset (read from its base station), and Bluetooth LE devices with the standard battery service. A background thread reads them once a minute, and only while the island shows them.
    /// </summary>
    class DeviceBatteries
    {
        const int RefreshMs = 60 * 1000;

        volatile List<DeviceCharge> snapshot = new List<DeviceCharge>();
        volatile bool active;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Thread thread;
        bool logged;

        /// <summary>False until the first read has finished.</summary>
        public volatile bool Ready;

        /// <summary>The last read. A new list replaces it, so a list that was handed out is never changed.</summary>
        public List<DeviceCharge> Snapshot { get { return snapshot; } }

        /// <summary>On: the devices are read at once, then every minute. Off: the reader keeps its last list and waits.</summary>
        public void SetActive(bool on)
        {
            active = on;
            if (!on) return;
            if (thread == null)
            {
                thread = new Thread(Loop) { IsBackground = true, Name = "Device charges" };
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
            }
            wake.Set();
        }

        void Loop()
        {
            while (true)
            {
                if (active)
                {
                    try { snapshot = Read(); }
                    catch (Exception ex)
                    {
                        if (!logged) { logged = true; Program.Log("BATTERY", ex); }
                        snapshot = new List<DeviceCharge>();
                    }
                    Ready = true;
                }
                wake.WaitOne(RefreshMs);
            }
        }

        /// <summary>Every battery that Windows lists, with its charge. A device that fails is left out and the others stay.</summary>
        List<DeviceCharge> Read()
        {
            var list = new List<DeviceCharge>();
            foreach (var info in Await(DeviceInformation.FindAllAsync(Battery.GetDeviceSelector()), 10))
            {
                try
                {
                    var battery = Await(Battery.FromIdAsync(info.Id), 5);
                    var report = battery == null ? null : battery.GetReport();
                    if (report == null || report.Status == BatteryStatus.NotPresent) continue;
                    int? percent = PercentOf(report.RemainingCapacityInMilliwattHours, report.FullChargeCapacityInMilliwattHours);
                    if (percent == null) continue;
                    list.Add(new DeviceCharge
                    {
                        Name = string.IsNullOrWhiteSpace(info.Name) ? "Battery" : info.Name,
                        Percent = percent.Value,
                        Charging = report.Status == BatteryStatus.Charging,
                        Laptop = info.Id.IndexOf("PNP0C0A", StringComparison.OrdinalIgnoreCase) >= 0,   // the ACPI battery of a laptop
                    });
                }
                catch (Exception ex)
                {
                    if (!logged) { logged = true; Program.Log("BATTERY", ex); }
                }
            }
            // a headset that keeps its charge in its own base station: read over USB HID, with the same request its own software uses
            try
            {
                var headset = SteelSeriesBattery.Read();
                if (headset != null) list.Add(new DeviceCharge { Name = headset.Name, Percent = headset.Percent, Charging = headset.Charging });
            }
            catch (Exception ex)
            {
                if (!logged) { logged = true; Program.Log("BATTERY", ex); }
            }
            // Bluetooth LE devices with the standard battery service; a device that Windows already listed is not listed twice
            try
            {
                foreach (var device in GattBattery.Read())
                    if (!list.Exists(d => d.Name == device.Name)) list.Add(device);
            }
            catch (Exception ex)
            {
                if (!logged) { logged = true; Program.Log("BATTERY", ex); }
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        /// <summary>The charge in percent from the remaining and the full capacity; null when Windows does not give both.</summary>
        public static int? PercentOf(int? remaining, int? full)
        {
            if (!remaining.HasValue || !full.HasValue || full.Value <= 0) return null;
            double p = remaining.Value * 100.0 / full.Value;
            return (int)Math.Round(Math.Max(0, Math.Min(100, p)));
        }

        /// <summary>Waits for a WinRT operation on the reader thread, and gives up after a few seconds.</summary>
        internal static T Await<T>(IAsyncOperation<T> op, int seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (op.Status == AsyncStatus.Started)
            {
                if (DateTime.UtcNow > until) { op.Cancel(); throw new TimeoutException("battery operation timed out"); }
                Thread.Sleep(10);
            }
            if (op.Status != AsyncStatus.Completed) throw new InvalidOperationException("battery operation failed");
            return op.GetResults();
        }
    }
}
