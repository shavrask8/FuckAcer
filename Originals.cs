using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FuckAcer;

/// <summary>What the laptop looked like before Fuck Acer first touched each setting, so the uninstall can put exactly that back.
/// Each value is written once, just before the first change, and never overwritten.</summary>
static class Originals
{
    const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";

    public static void Remember(string what, Func<string?> read)
    {
        if (Prefs.Text("Orig_" + what) != null) return;
        if (read() is { } v) Prefs.SetText("Orig_" + what, v);
    }

    public static string? Get(string what) => Prefs.Text("Orig_" + what);

    /// <summary>Called before a mode is applied: the scheme, both power-mode overlays and the refresh rate.</summary>
    public static void RememberPower(Guid ours)
    {
        Remember("Scheme", () => PowerGetActiveScheme(IntPtr.Zero, out var p) == 0 ? ReadGuid(p) is var g && g != ours ? g.ToString() : null : null);
        using var k = Registry.LocalMachine.OpenSubKey(PowerKey);
        Remember("OverlayAc", () => k?.GetValue("ActiveOverlayAcPowerScheme") as string ?? Guid.Empty.ToString());
        Remember("OverlayDc", () => k?.GetValue("ActiveOverlayDcPowerScheme") as string ?? Guid.Empty.ToString());
        Remember("Hz", () => Native.CurrentHz() is int hz and > 0 ? hz.ToString() : null);
    }

    /// <summary>Puts the remembered power state back (the uninstall); falls back to Windows' Balanced.</summary>
    public static void RestorePower(Guid balanced)
    {
        var scheme = Guid.TryParse(Get("Scheme"), out var s) ? s : balanced;
        if (PowerSetActiveScheme(IntPtr.Zero, ref scheme) != 0) { var b = balanced; PowerSetActiveScheme(IntPtr.Zero, ref b); }
        var ac = Guid.TryParse(Get("OverlayAc"), out var a) ? a : Guid.Empty;
        var dc = Guid.TryParse(Get("OverlayDc"), out var d) ? d : Guid.Empty;
        // the overlay keys belong to the power service (read-only even for admins): set it the supported way, for the
        // power source we're on now; Windows keeps one overlay per source and we only ever changed it the same way
        Native.PowerSetActiveOverlayScheme(System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? ac : dc);
        if (int.TryParse(Get("Hz"), out var hz)) Native.SetHz(hz); else Native.SetRefresh(lowest: false);
    }

    static Guid ReadGuid(IntPtr p) { var g = Marshal.PtrToStructure<Guid>(p); LocalFree(p); return g; }

    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid guid);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
}
