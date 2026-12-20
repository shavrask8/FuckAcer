using System.Runtime.InteropServices;

namespace FuckAcer;

static class Native
{
    [DllImport("powrprof.dll")] public static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
    [DllImport("powrprof.dll")] public static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
    [DllImport("powrprof.dll")] public static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
    // Undocumented but stable since Win10 1709: the "Power mode" slider (Intel DTT follows it).
    [DllImport("powrprof.dll")] public static extern uint PowerSetActiveOverlayScheme(Guid overlay);
    [DllImport("powrprof.dll")] public static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);

    [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);


    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string? device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string? device, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);

    /// <summary>Sets the primary display to its lowest or highest refresh rate at the current resolution.</summary>
    // shortcut: acts on the primary display, which is the laptop panel unless an external monitor is made primary.
    public static int CurrentHz()
    {
        var cur = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        return EnumDisplaySettings(null, -1, ref cur) ? cur.dmDisplayFrequency : 0;
    }

    /// <summary>A given refresh rate, if the panel offers it at the current resolution.</summary>
    public static void SetHz(int hz)
    {
        var cur = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        if (!EnumDisplaySettings(null, -1, ref cur) || cur.dmDisplayFrequency == hz) return;
        var dm = new DEVMODE { dmSize = cur.dmSize };
        for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
            if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmDisplayFrequency == hz)
            {
                cur.dmDisplayFrequency = hz;
                cur.dmFields = 0x400000; // DM_DISPLAYFREQUENCY
                ChangeDisplaySettingsEx(null, ref cur, IntPtr.Zero, 1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero);
                return;
            }
    }

    public static void SetRefresh(bool lowest)
    {
        var cur = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        if (!EnumDisplaySettings(null, -1, ref cur)) return; // ENUM_CURRENT_SETTINGS
        int best = cur.dmDisplayFrequency;
        var dm = new DEVMODE { dmSize = cur.dmSize };
        for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
        {
            if (dm.dmPelsWidth != cur.dmPelsWidth || dm.dmPelsHeight != cur.dmPelsHeight || dm.dmBitsPerPel != cur.dmBitsPerPel) continue;
            if (lowest ? dm.dmDisplayFrequency < best : dm.dmDisplayFrequency > best) best = dm.dmDisplayFrequency;
        }
        if (best == cur.dmDisplayFrequency) return;
        cur.dmDisplayFrequency = best;
        cur.dmFields = 0x400000; // DM_DISPLAYFREQUENCY
        ChangeDisplaySettingsEx(null, ref cur, IntPtr.Zero, 1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero);
    }
}
