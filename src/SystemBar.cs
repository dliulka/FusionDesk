using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FusionDesk
{
    /// <summary>
    /// Hides the Windows taskbar (the island takes over its job) and gives its strip back to windows.
    /// Hiding = ShowWindow(SW_HIDE) on Shell_TrayWnd and Shell_SecondaryTrayWnd, plus the work area set to the
    /// full screen. The original work area is kept in settings (bar.wa), so it is restored even after a crash.
    /// </summary>
    static class SystemBar
    {
        const string WaKey = "bar.wa";
        const int SW_HIDE = 0, SW_SHOW = 5;
        const uint SPI_GETWORKAREA = 0x0030, SPI_SETWORKAREA = 0x002F, SPIF_SENDCHANGE = 0x0002;

        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SystemParametersInfo(uint action, uint param, ref Native.RECT rect, uint winIni);

        /// <summary>Taskbar windows of all monitors.</summary>
        public static List<IntPtr> Bars()
        {
            var list = new List<IntPtr>();
            var main = Native.FindWindow("Shell_TrayWnd", null);
            if (main != IntPtr.Zero) list.Add(main);
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (Native.ClassOf(h) == "Shell_SecondaryTrayWnd") list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static void Apply(Settings s, bool hide)
        {
            if (hide) Hide(s); else Show(s);
        }

        /// <summary>Called every second while hidden: Windows sometimes shows the bar again.</summary>
        public static void Enforce()
        {
            foreach (var h in Bars())
                if (Native.IsWindowVisible(h)) ShowWindow(h, SW_HIDE);
            var cur = WorkArea();
            var full = FullScreen();
            if (!Same(cur, full)) SetWorkArea(full);
        }

        static void Hide(Settings s)
        {
            var cur = WorkArea();
            // keep the first (real) work area; later hides must not overwrite it with the full screen
            if (s.Get(WaKey, "").Length == 0) s.Set(WaKey, Pack(cur));
            foreach (var h in Bars()) ShowWindow(h, SW_HIDE);
            var full = FullScreen();
            if (!Same(cur, full)) SetWorkArea(full);
        }

        static void Show(Settings s)
        {
            foreach (var h in Bars()) ShowWindow(h, SW_SHOW);
            Native.RECT saved;
            if (Unpack(s.Get(WaKey, ""), out saved))
            {
                SetWorkArea(saved);
                s.Set(WaKey, "");
            }
        }

        static Native.RECT WorkArea()
        {
            var r = new Native.RECT();
            SystemParametersInfo(SPI_GETWORKAREA, 0, ref r, 0);
            return r;
        }

        static void SetWorkArea(Native.RECT r)
        {
            SystemParametersInfo(SPI_SETWORKAREA, 0, ref r, SPIF_SENDCHANGE);
        }

        static Native.RECT FullScreen()
        {
            var b = Screen.PrimaryScreen.Bounds;
            return new Native.RECT { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
        }

        static bool Same(Native.RECT a, Native.RECT b)
        {
            return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
        }

        static string Pack(Native.RECT r)
        {
            return r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom;
        }

        static bool Unpack(string text, out Native.RECT r)
        {
            r = new Native.RECT();
            var p = text.Split(',');
            if (p.Length != 4) return false;
            int a, b, c, d;
            if (!int.TryParse(p[0], out a) || !int.TryParse(p[1], out b) ||
                !int.TryParse(p[2], out c) || !int.TryParse(p[3], out d)) return false;
            r.Left = a; r.Top = b; r.Right = c; r.Bottom = d;
            return true;
        }
    }
}
