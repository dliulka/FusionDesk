using System;
using System.Collections.Concurrent;
using System.Threading;
using Windows.Devices.Radios;
using Windows.Foundation;

namespace FusionDesk
{
    /// <summary>
    /// Wi-Fi and Bluetooth radios (WinRT). States are read on a background thread every few seconds;
    /// toggles are queued and run on the same thread, so the menu never waits for them.
    /// </summary>
    class RadioService
    {
        /// <summary>-1 = no such radio, 0 = off, 1 = on, 2 = present but disabled or unknown.</summary>
        public volatile int WifiState = -1, BtState = -1;

        readonly ConcurrentQueue<string> commands = new ConcurrentQueue<string>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool stop;
        bool logged;

        public void Start()
        {
            var t = new Thread(Loop) { IsBackground = true, Name = "Radios" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        public void Stop() { stop = true; wake.Set(); }

        /// <summary>Switch the first Wi-Fi ("wifi") or Bluetooth ("bt") radio on or off.</summary>
        public void Toggle(string what)
        {
            commands.Enqueue(what);
            wake.Set();
        }

        static T Await<T>(IAsyncOperation<T> op, int seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (op.Status == AsyncStatus.Started)
            {
                if (DateTime.UtcNow > until) { op.Cancel(); throw new TimeoutException("radio operation timed out"); }
                Thread.Sleep(10);
            }
            if (op.Status != AsyncStatus.Completed) throw new InvalidOperationException("radio operation failed");
            return op.GetResults();
        }

        static int Code(RadioState s)
        {
            return s == RadioState.On ? 1 : s == RadioState.Off ? 0 : 2;
        }

        void Loop()
        {
            try
            {
                if (Await(Radio.RequestAccessAsync(), 5) != RadioAccessStatus.Allowed) return;
            }
            catch (Exception ex) { Program.Log("RADIO", ex); return; }

            while (!stop)
            {
                try
                {
                    string what;
                    while (commands.TryDequeue(out what)) Flip(what);

                    int wifi = -1, bt = -1;
                    foreach (var r in Await(Radio.GetRadiosAsync(), 5))
                    {
                        if (r.Kind == RadioKind.WiFi && wifi < 0) wifi = Code(r.State);
                        else if (r.Kind == RadioKind.Bluetooth && bt < 0) bt = Code(r.State);
                    }
                    WifiState = wifi;
                    BtState = bt;
                }
                catch (Exception ex)
                {
                    WifiState = -1;
                    BtState = -1;
                    if (!logged) { logged = true; Program.Log("RADIO", ex); }
                }
                wake.WaitOne(2000);
            }
        }

        static void Flip(string what)
        {
            foreach (var r in Await(Radio.GetRadiosAsync(), 5))
            {
                bool match = what == "wifi" ? r.Kind == RadioKind.WiFi : r.Kind == RadioKind.Bluetooth;
                if (!match) continue;
                if (r.State == RadioState.On || r.State == RadioState.Off)
                    Await(r.SetStateAsync(r.State == RadioState.On ? RadioState.Off : RadioState.On), 10);
                return;
            }
        }
    }
}
