using System.Management;
using System.Runtime.InteropServices;

namespace FuckAcer;

/// <summary>What Acer Care Center does, without it: system facts, disk health, cleanup.</summary>
static class Care
{
    static IEnumerable<ManagementObject> Query(string scope, string wql)
    {
        try { return new ManagementObjectSearcher(scope, wql).Get().OfType<ManagementObject>().ToList(); }
        catch { return []; }
    }

    static string S(ManagementObject? o, string p) => o?[p]?.ToString()?.Trim() ?? "—";

    /// <summary>Label → value, in display order.</summary>
    public static List<(string, string)> SystemInfo()
    {
        var cs = Query(@"root\cimv2", "SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
        var bios = Query(@"root\cimv2", "SELECT SerialNumber, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
        var cpu = Query(@"root\cimv2", "SELECT Name FROM Win32_Processor").FirstOrDefault();
        var os = Query(@"root\cimv2", "SELECT Caption, Version, BuildNumber FROM Win32_OperatingSystem").FirstOrDefault();
        var gpus = Query(@"root\cimv2", "SELECT Name FROM Win32_VideoController").Select(g => S(g, "Name"));
        var ram = Query(@"root\cimv2", "SELECT Capacity, Speed FROM Win32_PhysicalMemory").ToList();
        double gb = ram.Sum(m => Convert.ToDouble(m["Capacity"] ?? 0)) / (1 << 30);
        string date = bios?["ReleaseDate"] is string d && d.Length >= 8 ? $"{d[6..8]}.{d[4..6]}.{d[..4]}" : "";
        return
        [
            (L.T("Модель"), $"{S(cs, "Manufacturer")} {S(cs, "Model")}"),
            (L.T("Серійний номер"), S(bios, "SerialNumber")),
            ("BIOS", $"{S(bios, "SMBIOSBIOSVersion")} {date}".Trim()),
            (L.T("Процесор"), S(cpu, "Name")),
            (L.T("Відеокарти"), string.Join(" · ", gpus)),
            (L.T("Пам'ять"), L.F("{0:0} ГБ", gb) + (ram.FirstOrDefault()?["Speed"] is { } sp ? L.F(", {0} МГц, планок: {1}", sp, ram.Count) : "")),
            ("Windows", $"{S(os, "Caption")} ({S(os, "BuildNumber")})"),
        ];
    }

    public record Disk(string Name, string Size, string Health, string? Wear, string? Temp, string? Hours, bool Ok);

    /// <summary>Health from Windows' storage stack; wear, temperature and hours from the drive's SMART counters.</summary>
    public static List<Disk> Disks()
    {
        var list = new List<Disk>();
        foreach (var d in Query(@"root\Microsoft\Windows\Storage", "SELECT * FROM MSFT_PhysicalDisk"))
        {
            int health = Convert.ToInt32(d["HealthStatus"] ?? 0); // 0 healthy, 1 warning, 2 unhealthy
            string? wear = null, temp = null, hours = null;
            try
            {
                // the PowerShell cmdlet's "method" is really this association
                foreach (ManagementObject rc in d.GetRelated("MSFT_StorageReliabilityCounter"))
                {
                    if (rc["Wear"] is { } w) wear = $"{w}%";
                    if (rc["Temperature"] is { } t && Convert.ToInt32(t) > 0) temp = $"{t}°C";
                    if (rc["PowerOnHours"] is { } h) hours = L.F("{0} год", h);
                }
            }
            catch { /* counters need admin and a driver that reports them; the health status is enough */ }
            // Windows' counters are wrong on some NVMe drivers (this Micron: wear 0 vs 11% in its own log), so the drive's log wins
            if (NvmeHealth(Convert.ToInt32(d["DeviceId"] ?? -1)) is { } log)
            {
                wear = $"{log[5]}%";
                if (BitConverter.ToUInt16(log, 1) is var k and > 273) temp = $"{k - 273}°C";
                hours = L.F("{0} год", BitConverter.ToUInt64(log, 128));
                if (log[0] != 0 && health == 0) health = 1; // the drive itself raises a critical warning
            }
            double size = Convert.ToDouble(d["Size"] ?? 0) / 1e9;
            list.Add(new(S(d, "FriendlyName"), L.F("{0:0} ГБ", size), health switch { 0 => L.T("Справний"), 1 => L.T("Є попередження"), _ => L.T("Несправний") }, wear, temp, hours, health == 0));
        }
        return list;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, byte[] inBuf, int inLen, byte[] outBuf, int outLen, out int returned, IntPtr overlapped);

    /// <summary>The NVMe SMART / health log page (512 bytes, layout per the NVMe spec), or null for SATA drives and failures.</summary>
    static byte[]? NvmeHealth(int disk)
    {
        if (disk < 0) return null;
        using var h = CreateFile(@"\\.\PhysicalDrive" + disk, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;
        const int head = 8 + 40, len = 512; // STORAGE_PROPERTY_QUERY prefix + STORAGE_PROTOCOL_SPECIFIC_DATA
        var buf = new byte[head + len];
        int[] query = [50, 0, 3, 2, 2, 0, 40, len]; // ProtocolSpecificProperty, standard query, NVMe, log page, page 2 (health), -, data offset, data length
        for (int i = 0; i < query.Length; i++) BitConverter.GetBytes(query[i]).CopyTo(buf, i * 4);
        if (!DeviceIoControl(h, 0x2D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */, buf, buf.Length, buf, buf.Length, out _, IntPtr.Zero)) return null;
        return buf[head..];
    }

    // ---------- cleanup ----------

    public record Junk(string Id, string Title, string Note);

    public static readonly Junk[] Kinds =
    [
        new("temp", L.T("Тимчасові файли"), L.T("Старші за добу, у папках Temp користувача й Windows")),
        new("browsers", L.T("Кеш браузерів"), L.T("Edge, Chrome, Brave, Opera, Firefox: сайти просто завантажаться заново")),
        new("bin", L.T("Кошик"), L.T("Усе, що зараз у кошику")),
    ];

    static IEnumerable<string> Folders(string id)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        switch (id)
        {
            case "temp":
                yield return Path.GetTempPath();
                yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
                break;
            case "browsers":
                foreach (var root in new[] { @"Microsoft\Edge\User Data", @"Google\Chrome\User Data", @"BraveSoftware\Brave-Browser\User Data" }.Select(r => Path.Combine(local, r)).Where(Directory.Exists))
                    foreach (var profile in Directory.EnumerateDirectories(root))
                        foreach (var c in new[] { @"Cache\Cache_Data", "Code Cache", "GPUCache" })
                            yield return Path.Combine(profile, c);
                foreach (var opera in new[] { @"Opera Software\Opera Stable", @"Opera Software\Opera GX Stable" })
                    yield return Path.Combine(local, opera, @"Cache\Cache_Data");
                var ff = Path.Combine(local, @"Mozilla\Firefox\Profiles");
                if (Directory.Exists(ff)) foreach (var p in Directory.EnumerateDirectories(ff)) yield return Path.Combine(p, "cache2");
                break;
        }
    }

    // temp files a running program still uses are recent; a day's margin keeps them safe
    static bool Old(string id, FileInfo f) => id != "temp" || f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1);

    static IEnumerable<FileInfo> Files(string id) =>
        Folders(id).Where(Directory.Exists).SelectMany(dir =>
        {
            try { return new DirectoryInfo(dir).EnumerateFiles("*", new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }); }
            catch { return []; }
        }).Where(f => Old(id, f));

    public static long Size(string id)
    {
        if (id == "bin") { var q = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() }; return SHQueryRecycleBin(null, ref q) == 0 ? q.i64Size : 0; }
        long sum = 0;
        foreach (var f in Files(id)) try { sum += f.Length; } catch { }
        return sum;
    }

    /// <summary>Deletes what it can; files in use are skipped. Returns bytes freed.</summary>
    public static long Clean(string id)
    {
        if (id == "bin") { long before = Size("bin"); SHEmptyRecycleBin(IntPtr.Zero, null, 0x7 /* no confirm, no progress, no sound */); return before - Size("bin"); }
        long freed = 0;
        foreach (var f in Files(id).ToList())
            try { long len = f.Length; f.Delete(); freed += len; } catch { }
        return freed;
    }

    public static string Bytes(long b) => b >= 1L << 30 ? L.F("{0:0.0} ГБ", b / (double)(1L << 30)) : b >= 1 << 20 ? L.F("{0:0} МБ", b / (double)(1 << 20)) : b > 0 ? L.F("{0:0} КБ", b / 1024.0) : "0";

    [StructLayout(LayoutKind.Sequential)] struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);
}
