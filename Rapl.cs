using System.Runtime.InteropServices;

namespace FuckAcer;

/// <summary>CPU package power from Intel RAPL, via Windows' "Energy Meter" performance counters (PDH).
/// Unlike the battery rate, this works on the charger too.</summary>
sealed class Rapl : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out PDH_FMT_COUNTERVALUE value);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);
    [StructLayout(LayoutKind.Explicit)] struct PDH_FMT_COUNTERVALUE { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }

    readonly IntPtr query, package, performance;

    public Rapl()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return;
        if (PdhAddEnglishCounter(query, @"\Energy Meter(rapl_package0_pkg)\Power", IntPtr.Zero, out package) != 0) package = IntPtr.Zero;
        if (PdhAddEnglishCounter(query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out performance) != 0) performance = IntPtr.Zero;
    }

    /// <summary>Watts, or null when the machine has no RAPL counter.</summary>
    public double? PackageWatts()
    {
        if (package == IntPtr.Zero || PdhCollectQueryData(query) != 0) return null;
        return PdhGetFormattedCounterValue(package, 0x200 /* PDH_FMT_DOUBLE */, IntPtr.Zero, out var v) == 0 && v.Status == 0 ? v.Value / 1000 : null;
    }

    /// <summary>The average clock right now, MHz (nominal × "% Processor Performance"), from the last PackageWatts() sample.</summary>
    public int? EffectiveMhz()
    {
        if (performance == IntPtr.Zero || PdhGetFormattedCounterValue(performance, 0x200, IntPtr.Zero, out var v) != 0 || v.Status != 0) return null;
        var nominal = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")?.GetValue("~MHz") as int?;
        return nominal is int n ? (int)(n * v.Value / 100) : null;
    }

    public void Dispose() { if (query != IntPtr.Zero) PdhCloseQuery(query); }
}
