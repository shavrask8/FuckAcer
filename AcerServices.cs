using System.Diagnostics;
using System.Management;

namespace FuckAcer;

/// <summary>A group of Acer background services that can be switched off (Disabled + stopped) and back on (Automatic + started).
/// Two groups: the ones that fight our Fn+F mode switch, and the rest of Acer Sense / Care Center, which Fuck Acer replaces.</summary>
sealed class AcerServices(string[] names, string[] helpers)
{
    /// <summary>Quick Access handled Fn+F on this Aspire; System Monitor runs Acer's "operating mode" logic.</summary>
    public static readonly AcerServices Keys = new(["AcerQAAgentSvis", "ASMSvc"], ["AQAUserPS"]);

    /// <summary>Care Center, Device Info, Experience Zone, Acer Service: what Acer Sense and Care Center run on.</summary>
    public static readonly AcerServices Rest = new(["AcerCCAgentSvis", "AcerDIAgentSvis", "AcerEZSvc", "AcerServiceSvc"], ["ACCUserPS", "AcerSense"]);

    public static readonly AcerServices[] All = [Keys, Rest];

    IEnumerable<ManagementObject> Present()
    {
        var where = string.Join(" OR ", names.Select(n => $"Name='{n}'"));
        try { return new ManagementObjectSearcher($"SELECT Name, StartMode, State FROM Win32_Service WHERE {where}").Get().Cast<ManagementObject>().ToList(); }
        catch (ManagementException) { return []; }
    }

    /// <summary>False when this laptop has none of them (another Acer model, or Acer software removed).</summary>
    public bool Exist => Present().Any();

    public bool Disabled => Present() is var s && s.Any() && s.All(x => (string)x["StartMode"] == "Disabled");

    /// <summary>For the uninstall: every service of the group that is Disabled goes back to Automatic and starts, even if only some were off.</summary>
    public void Restore()
    {
        foreach (var svc in Present().Where(x => (string)x["StartMode"] == "Disabled"))
        {
            svc.InvokeMethod("ChangeStartMode", ["Automatic"]);
            svc.InvokeMethod("StartService", null);
        }
    }

    public void Set(bool disable)
    {
        foreach (var svc in Present())
        {
            svc.InvokeMethod("ChangeStartMode", [disable ? "Disabled" : "Automatic"]);
            svc.InvokeMethod(disable ? "StopService" : "StartService", null);
        }
        // their per-user helpers keep running after the services stop
        if (disable)
            foreach (var name in helpers)
                foreach (var p in Process.GetProcessesByName(name)) { try { p.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
    }
}
