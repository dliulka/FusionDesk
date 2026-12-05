using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FusionDesk
{
    /// <summary>
    /// Colours the Windows taskbar via SetWindowCompositionAttribute (clear / tint / blur / acrylic).
    /// On Windows 11 the taskbar is XAML and this call does not change its look. It only matters while the
    /// bar is shown (see SystemBar, which hides it by default).
    /// </summary>
    class TaskbarManager
    {
        public static readonly string[] Modes = { "normal", "clear", "tint", "blur", "acrylic" };
        public static readonly string[] ModeNames = { "Обычная (Windows)", "Прозрачная", "Цветная", "Размытие", "Акрил" };

        readonly Settings s;
        readonly Timer timer = new Timer();
        readonly Dictionary<IntPtr, string> applied = new Dictionary<IntPtr, string>();
        bool running;

        public TaskbarManager(Settings s)
        {
            this.s = s;
            timer.Interval = 300;
            timer.Tick += delegate { Apply(); };
        }

        public string Mode { get { return s.Get("taskbar.mode", "clear"); } set { s.Set("taskbar.mode", value); applied.Clear(); } }
        public string MaxMode { get { return s.Get("taskbar.maxmode", "same"); } set { s.Set("taskbar.maxmode", value); applied.Clear(); } }
        public Color Tint { get { return s.GetColor("taskbar.color", Color.FromArgb(0x40, 0x10, 0x10, 0x10)); } set { s.SetColor("taskbar.color", value); } }

        public void Start() { running = true; timer.Start(); Apply(); }

        public void Stop()
        {
            running = false;
            timer.Stop();
            foreach (var tb in SystemBar.Bars()) SetAccent(tb, 0, 0, 0);
            applied.Clear();
        }

        HashSet<IntPtr> MonitorsWithMaximized()
        {
            var set = new HashSet<IntPtr>();
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (Native.IsWindowVisible(h) && Native.IsZoomed(h) && !Native.IsIconic(h) && !Native.IsCloaked(h))
                    set.Add(Native.MonitorFromWindow(h, 2));
                return true;
            }, IntPtr.Zero);
            return set;
        }

        void Apply()
        {
            if (!running) return;
            var bars = SystemBar.Bars();
            if (bars.Count == 0) return;

            string mode = Mode, maxMode = MaxMode;
            HashSet<IntPtr> maxed = (maxMode != "same") ? MonitorsWithMaximized() : null;
            Color c = Tint;
            foreach (var tb in bars)
            {
                string m = mode;
                if (maxed != null && maxed.Contains(Native.MonitorFromWindow(tb, 2))) m = maxMode;
                string prev;
                applied.TryGetValue(tb, out prev);
                applied[tb] = m;
                switch (m)
                {
                    case "clear": SetAccent(tb, 2, 2, 0); break;
                    case "tint": SetAccent(tb, 2, 2, Abgr(c)); break;
                    case "blur": SetAccent(tb, 3, 2, Abgr(c)); break;
                    case "acrylic": SetAccent(tb, 4, 2, Abgr(Color.FromArgb(Math.Max(1, (int)c.A), c))); break;
                    default: if (prev != "normal") SetAccent(tb, 0, 0, 0); break;
                }
            }
        }

        static uint Abgr(Color c)
        {
            return ((uint)c.A << 24) | ((uint)c.B << 16) | ((uint)c.G << 8) | c.R;
        }

        static void SetAccent(IntPtr hwnd, int state, int flags, uint color)
        {
            var accent = new Native.AccentPolicy { AccentState = state, AccentFlags = flags, GradientColor = color };
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new Native.WinCompatTrData { Attribute = 19 /*WCA_ACCENT_POLICY*/, Data = ptr, SizeOfData = size };
                Native.SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
    }
}
