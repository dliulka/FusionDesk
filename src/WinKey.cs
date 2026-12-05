using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace FusionDesk
{
    /// <summary>
    /// The rules for the Windows key, kept apart from the hook so that they can be tested without pressing keys.
    /// A plain tap of Win is taken away from Windows and reported as <see cref="Tapped"/>. When another key is
    /// pressed while Win is held, Windows gets the Win key back (marked as ours), so Win+E, Win+D and the rest work as before.
    /// </summary>
    class WinKeyFilter
    {
        public const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;

        /// <summary>Is the Windows key FusionDesk's right now (island shown, not in a game, option on)?</summary>
        public Func<bool> Wanted = delegate { return false; };

        /// <summary>Shift, Ctrl or Alt is held: Win combinations keep Windows' own behaviour.</summary>
        public Func<bool> ModifierHeld = delegate { return false; };

        /// <summary>Presses (true) or releases (false) the Windows key on Windows' side.</summary>
        public Action<bool> SendWin = delegate { };

        /// <summary>A plain tap: Win was pressed and released with no other key in between.</summary>
        public Action Tapped = delegate { };

        int heldVk;     // the Win key that went down and was taken away (0 = none); its release has not arrived yet
        int passVk;     // the Win key whose press belongs to Windows, so all of it goes through (0 = none)
        bool combo;     // another key came while Win was held, so Windows has been given Win down

        /// <summary>Returns true when the event must not reach Windows.</summary>
        public bool Handle(int vk, bool down, bool injected)
        {
            if (injected) return false;   // our own keys and other programs' injected keys pass unchanged

            bool win = vk == VK_LWIN || vk == VK_RWIN;
            if (!win)
            {
                if (down && heldVk != 0 && !combo) { combo = true; SendWin(true); }
                return false;
            }

            if (down)
            {
                if (heldVk != 0)
                {
                    if (vk == heldVk) return true;                // auto-repeat of the Win key taken away
                    if (!combo) { combo = true; SendWin(true); }  // the other Win key: a combination, Windows gets it
                    return false;
                }
                if (passVk != 0) return false;                    // a press that belongs to Windows, or its auto-repeat
                if (!Wanted() || ModifierHeld()) { passVk = vk; return false; }
                heldVk = vk;
                combo = false;
                return true;
            }

            if (vk == passVk) { passVk = 0; return false; }
            if (vk != heldVk) return false;                       // Windows' own key comes up, or a stray release
            heldVk = 0;
            if (combo) { combo = false; SendWin(false); return true; }
            Tapped();
            return true;
        }
    }

    /// <summary>
    /// The Windows key hook: a low-level keyboard hook on its own thread, feeding <see cref="WinKeyFilter"/>.
    /// It looks at the Windows key only; every other key is passed on untouched and nothing is recorded.
    /// </summary>
    static class WinKey
    {
        /// <summary>Set by the island. When false the hook passes everything through and Win works as usual.</summary>
        public static volatile bool Enabled;

        /// <summary>A plain Win tap. Raised on the hook thread: the handler must only hand the work to the UI thread.</summary>
        public static event Action Tapped;

        const int WH_KEYBOARD_LL = 13;
        const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        const uint LLKHF_INJECTED = 0x10;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const short KeyDownBit = unchecked((short)0x8000);

        delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public Native.POINT pt; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);

        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] static extern void keybd_event(byte vKey, byte scan, uint flags, UIntPtr extraInfo);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

        static readonly HookProc proc = Callback;   // kept in a field: the hook must not be garbage collected
        static readonly WinKeyFilter filter = new WinKeyFilter
        {
            Wanted = delegate { return Enabled; },
            ModifierHeld = AnyModifierHeld,
            SendWin = SendWinKey,
            Tapped = RaiseTapped
        };

        static IntPtr hook = IntPtr.Zero;   // written and read on the hook thread only
        static Thread thread;
        static readonly object gate = new object();

        /// <summary>Installs the hook on its own thread, once. If Windows refuses it, the Win key keeps working as before.</summary>
        public static void Start()
        {
            lock (gate)
            {
                if (thread != null) return;
                thread = new Thread(Loop) { IsBackground = true, Name = "FusionDesk Win key" };
                thread.Start();
            }
        }

        static void Loop()
        {
            try
            {
                hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero)
                {
                    Program.Log("WINKEY", new Win32Exception(Marshal.GetLastWin32Error()));
                    return;
                }
                Program.Info("WINKEY", "keyboard hook installed");
                // the hook is called from this thread's message loop; nothing else is posted to it
                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
            }
            catch (Exception ex) { Program.Log("WINKEY", ex); }
        }

        static IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    int msg = wParam.ToInt32();
                    bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                    bool up = msg == WM_KEYUP || msg == WM_SYSKEYUP;
                    if ((down || up) && filter.Handle((int)k.vkCode, down, (k.flags & LLKHF_INJECTED) != 0))
                        return new IntPtr(1);   // swallowed: Windows does not see this key
                }
                catch (Exception ex) { Program.Log("WINKEY", ex); }
            }
            return CallNextHookEx(hook, nCode, wParam, lParam);
        }

        static bool AnyModifierHeld()
        {
            return (GetAsyncKeyState(0x10 /*Shift*/) & KeyDownBit) != 0 ||
                   (GetAsyncKeyState(0x11 /*Ctrl*/) & KeyDownBit) != 0 ||
                   (GetAsyncKeyState(0x12 /*Alt*/) & KeyDownBit) != 0;
        }

        /// <summary>Gives Windows the Win key. The event is marked as injected, so this hook ignores it.</summary>
        static void SendWinKey(bool down)
        {
            keybd_event((byte)WinKeyFilter.VK_LWIN, 0, down ? 0u : KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        static void RaiseTapped()
        {
            Action h = Tapped;
            if (h != null) h();
        }
    }
}
