using System.Diagnostics;
using System.Management;
using System.Xml;

namespace FuckAcer;

/// <param name="DesignWh">capacity when new</param>
/// <param name="FullWh">what it holds now when full</param>
/// <param name="Cycles">null when the battery doesn't report it (this Acer says 0)</param>
record BatteryHealth(double DesignWh, double FullWh, int? Cycles, string Maker, string Chemistry)
{
    public int Percent => DesignWh > 0 ? (int)Math.Round(FullWh * 100 / DesignWh) : 0;
}

static class Battery
{
    /// <summary>Design capacity isn't readable through WMI here (BatteryStaticData fails), but Windows'
    /// own battery report has it. Takes ~1 s, so call it off the UI thread and keep the result.</summary>
    public static BatteryHealth? Health()
    {
        var file = Path.Combine(Path.GetTempPath(), "fuckacer-battery.xml");
        try
        {
            using (var p = Process.Start(new ProcessStartInfo("powercfg.exe", $"/batteryreport /xml /output \"{file}\"")
                   { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            {
                p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(15000) || p.ExitCode != 0) return null;
            }
            var x = new XmlDocument();
            x.Load(file);
            var ns = new XmlNamespaceManager(x.NameTable);
            ns.AddNamespace("b", "http://schemas.microsoft.com/battery/2012");
            var b = x.SelectSingleNode("//b:Batteries/b:Battery", ns);
            if (b == null) return null;
            string Get(string n) => b.SelectSingleNode("b:" + n, ns)?.InnerText ?? "";
            int cycles = int.TryParse(Get("CycleCount"), out var c) ? c : 0;
            return new BatteryHealth(double.Parse(Get("DesignCapacity")) / 1000, double.Parse(Get("FullChargeCapacity")) / 1000,
                                     cycles > 0 ? cycles : null, Get("Manufacturer"), Get("Chemistry"));
        }
        catch (Exception e) when (e is XmlException or FormatException or IOException or System.ComponentModel.Win32Exception) { return null; }
        finally { try { File.Delete(file); } catch (IOException) { } }
    }

    // Acer "battery health" mode (stop charging at 80 %), the same WMI call Acer Care Center makes:
    // BatteryControl.Get/SetBatteryHealthControl, battery 1, function bit 0.
    static ManagementObject? Control()
    {
        try { return new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryControl").Get().Cast<ManagementObject>().FirstOrDefault(); }
        catch (ManagementException) { return null; }
    }

    /// <summary>null when this laptop has no such control.</summary>
    public static bool? ChargeLimit
    {
        get
        {
            using var c = Control();
            if (c == null) return null;
            try
            {
                var p = c.GetMethodParameters("GetBatteryHealthControlStatus");
                p["uBatteryNo"] = (byte)1; p["uFunctionQuery"] = (byte)1; p["uReserved"] = new byte[2];
                var o = c.InvokeMethod("GetBatteryHealthControlStatus", p, null);
                if (((byte)o["uFunctionList"] & 1) == 0) return null; // health mode not supported
                return ((byte[])o["uFunctionStatus"])[0] == 1;
            }
            catch (ManagementException) { return null; }
        }
        set
        {
            Originals.Remember("ChargeLimit", () => ChargeLimit?.ToString());
            using var c = Control() ?? throw new InvalidOperationException(L.T("Ноутбук не підтримує ліміт заряду"));
            var p = c.GetMethodParameters("SetBatteryHealthControl");
            p["uBatteryNo"] = (byte)1; p["uFunctionMask"] = (byte)1; p["uFunctionStatus"] = (byte)(value == true ? 1 : 0); p["uReservedIn"] = new byte[5];
            var o = c.InvokeMethod("SetBatteryHealthControl", p, null);
            if (Convert.ToInt32(o["uReturn"]) != 0) throw new InvalidOperationException(L.T("Прошивка відхилила команду"));
        }
    }
}
