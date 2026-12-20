using System.Management;

namespace FuckAcer;

/// <summary>Power-off USB charging, straight through Acer's firmware (no Acer service needed).
/// APGe function 4, found by watching it while Acer Sense toggled it:
/// get → [status 0][flags, 0x10 = on][battery floor %]; set ← [4][flags][floor %].
/// The floor: charging stops when the battery falls under it (Acer offers 10, 20, 30).</summary>
static class UsbCharge
{
    const string Scope = @"root\wmi";

    static ManagementObject? Action() =>
        new ManagementObjectSearcher(Scope, "SELECT * FROM APGeAction").Get().OfType<ManagementObject>().FirstOrDefault();

    static ulong? Raw()
    {
        using var a = Action();
        if (a == null) return null;
        var outp = a.InvokeMethod("GetFunction", a.GetMethodParameters("GetFunction") is { } p ? Fill(p, "uiInput", 4u) : null, null);
        ulong v = Convert.ToUInt64(outp["uiOutput"]);
        return (v & 0xFF) == 0 ? v : null; // a non-zero low byte is the firmware saying "not supported"
    }

    /// <summary>null when this laptop's firmware doesn't have the feature.</summary>
    public static (bool On, int Floor)? Get()
    {
        try { return Raw() is { } v ? (((v >> 8) & 0x10) != 0, (int)((v >> 16) & 0xFF)) : null; }
        catch { return null; }
    }

    public static void Set(bool on, int floor)
    {
        ulong v = Raw() ?? throw new InvalidOperationException(L.T("прошивка не підтримує"));
        Originals.Remember("Usb", () => $"{((v >> 8) & 0x10) != 0}:{(v >> 16) & 0xFF}");
        ulong flags = (v >> 8) & 0xFF;
        flags = on ? flags | 0x10 : flags & ~0x10UL;
        using var a = Action()!;
        var p = Fill(a.GetMethodParameters("SetFunction"), "uiInput", 4UL | flags << 8 | (ulong)Math.Clamp(floor, 0, 100) << 16);
        var outp = a.InvokeMethod("SetFunction", p, null);
        if (Convert.ToUInt32(outp["uiOutput"]) != 0) throw new InvalidOperationException(L.T("прошивка відмовила"));
    }

    static ManagementBaseObject Fill(ManagementBaseObject p, string name, object value) { p[name] = value; return p; }
}
