using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace FusionDesk
{
    // IShellItemImageFactory: the shell's own icon for any item, including Store, MSIX and AppUserModelID apps.
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Native.SIZE size, int flags, out IntPtr hbitmap);
    }

    static class ShellIcons
    {
        const int SIIGBF_ICONONLY = 0x04;
        static readonly Guid FactoryIid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

        /// <summary>The icon of a shell app by its AppUserModelID, or null when the shell has none. Call from an STA thread.</summary>
        public static Bitmap Get(string appId, int size)
        {
            IShellItemImageFactory factory;
            Guid iid = FactoryIid;
            try { SHCreateItemFromParsingName("shell:AppsFolder\\" + appId, IntPtr.Zero, ref iid, out factory); }
            catch (Exception) { return null; }

            IntPtr hbm;
            if (factory.GetImage(new Native.SIZE(size, size), SIIGBF_ICONONLY, out hbm) != 0 || hbm == IntPtr.Zero) return null;
            try
            {
                using (var img = Image.FromHbitmap(hbm)) return new Bitmap(img);
            }
            finally { Native.DeleteObject(hbm); }
        }
    }
}
