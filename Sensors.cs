using System.Management;
using Forms = System.Windows.Forms;

namespace FuckAcer;

/// <param name="Watts">battery power now: negative = discharging, positive = charging, null = not flowing (on AC, full)</param>
/// <param name="AvgWatts">smoothed |Watts|, what the estimate uses</param>
/// <param name="Estimate">time to empty when discharging, to full when charging</param>
record Reading(int? CpuTemp, int? GpuTemp, int? Fan1, int? Fan2, int CpuLoad,
               int Battery, bool Online, double? Watts, double? AvgWatts,
               double? RemainingWh, double? FullWh, TimeSpan? Estimate, double? CpuWatts);

/// <summary>Reads Acer's EC sensors (same WMI interface Acer Sense uses), battery and CPU load.</summary>
sealed class Sensors
{
    readonly ManagementObject? acer;
    readonly Rapl rapl = new();
    long idle0, total0;
    double? avg; bool avgDischarging;

    public string Model { get; } = L.T("Ноутбук");

    public Sensors()
    {
        try { acer = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM AcerGamingFunction").Get().Cast<ManagementObject>().FirstOrDefault(); }
        catch (ManagementException) { }
        try
        {
            var cs = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem").Get().Cast<ManagementObject>().First();
            Model = $"{cs["Manufacturer"]} {cs["Model"]}".Trim();
        }
        catch (ManagementException) { }
    }

    // GetGamingSysInfo: input = (sensor << 8) | 1, output bits 0-7 = status (0 ok), 8-23 = value
    int? Acer(byte sensor)
    {
        if (acer == null) return null;
        try
        {
            var p = acer.GetMethodParameters("GetGamingSysInfo");
            p["gmInput"] = (uint)(sensor << 8 | 1);
            var v = (ulong)acer.InvokeMethod("GetGamingSysInfo", p, null)["gmOutput"];
            return (v & 0xFF) == 0 ? (int)(v >> 8 & 0xFFFF) : null;
        }
        catch (ManagementException) { return null; }
    }

    int CpuLoad()
    {
        Native.GetSystemTimes(out var idle, out var kernel, out var user);
        long total = kernel + user; // kernel time includes idle
        long di = idle - idle0, dt = total - total0;
        idle0 = idle; total0 = total;
        return dt <= 0 ? 0 : (int)Math.Clamp(100 - di * 100 / dt, 0, 100);
    }

    static ManagementObject? Wmi(string query)
    {
        try { return new ManagementObjectSearcher(@"root\wmi", query).Get().Cast<ManagementObject>().FirstOrDefault(); }
        catch (ManagementException) { return null; }
    }

    public Reading Read()
    {
        var ps = Forms.SystemInformation.PowerStatus;
        double? watts = null, remaining = null, full = null;
        if (Wmi("SELECT DischargeRate, ChargeRate, RemainingCapacity FROM BatteryStatus") is { } b)
        {
            int dis = Convert.ToInt32(b["DischargeRate"]), chg = Convert.ToInt32(b["ChargeRate"]);
            if (dis > 0) watts = -dis / 1000.0; else if (chg > 0) watts = chg / 1000.0;
            remaining = Convert.ToInt32(b["RemainingCapacity"]) / 1000.0;
        }
        if (Wmi("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity") is { } f)
            full = Convert.ToInt32(f["FullChargedCapacity"]) / 1000.0;

        // exponential average (~10 s at a 2 s poll) so the estimate doesn't jump with every spike; restart on plug/unplug
        if (watts is { } w)
        {
            bool dis = w < 0;
            avg = avg is { } a && dis == avgDischarging ? a + 0.2 * (Math.Abs(w) - a) : Math.Abs(w);
            avgDischarging = dis;
        }
        else avg = null;

        TimeSpan? estimate = null;
        if (avg is > 0.3 && remaining is { } rem)
        {
            double hours = avgDischarging ? rem / avg.Value : full is { } fu ? Math.Max(0, fu - rem) / avg.Value : -1;
            if (hours is >= 0 and < 48) estimate = TimeSpan.FromHours(hours);
        }

        return new Reading(
            CpuTemp: Acer(0x01), GpuTemp: Acer(0x0A), Fan1: Acer(0x02), Fan2: Acer(0x06),
            CpuLoad: CpuLoad(),
            Battery: (int)Math.Round(ps.BatteryLifePercent * 100),
            Online: ps.PowerLineStatus == Forms.PowerLineStatus.Online,
            Watts: watts, AvgWatts: avg, RemainingWh: remaining, FullWh: full, Estimate: estimate, CpuWatts: rapl.PackageWatts());
    }
}
