using System.Diagnostics;
using Microsoft.Win32;
using static FuckAcer.Native;

namespace FuckAcer;

/// <param name="Boost">PERFBOOSTMODE: 0 off, 1 on, 2 aggressive, 3 efficient (measured: as eager as 2 here)</param>
/// <param name="Sched">heterogeneous scheduling: 3 E-cores only, 4 prefer E-cores, 5 automatic</param>
/// <param name="Cooling">SYSCOOLPOL: 0 passive (slow CPU before fans), 1 active</param>
/// <param name="SaverAt">battery % at which Windows energy saver turns on (100 = always on battery)</param>
/// <param name="Glyph">Segoe Fluent Icons glyph</param>
/// <param name="PCores">CPMAXCORES: % of performance cores allowed to stay unparked</param>
/// <param name="Dim">screen brightness while Windows energy saver is on, % of normal (Windows default 70)</param>
/// <param name="Lean">turn Windows transparency effects off while in this mode (as Acer's Eco+ does)</param>
record Mode(string Id, string Name, string Desc, string Glyph, Guid Overlay,
            int MaxCpu, int Boost, int Epp, int Sched, int Cooling,
            int Aspm, int Wifi, int Igpu, bool LowHz, int SaverAt,
            int PCores = 100, int Dim = 70, bool Lean = false)
{
    /// <summary>Name that fits under a quick-panel tile.</summary>
    public string Short => Id switch { "ultra" => L.T("Ультра"), "eco" => L.T("Економія"), "quiet" => L.T("Тихий"), "balanced" => L.T("Баланс"), _ => L.T("Потужний") };
}

static class Modes
{
    static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    static readonly Guid BalancedOverlay = Guid.Empty;
    static readonly Guid Performance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    public static readonly Mode[] All =
    [
        new("ultra", L.T("Ультра-економія"), L.T("Максимум часу від батареї: лише енергоефективні ядра, процесор до 60%, 60 Гц, темніший екран, без ефектів прозорості."),
            "\uEC0A", Efficiency, 60, 0, 100, 3, 0, 2, 3, 0, true, 100, PCores: 25, Dim: 50, Lean: true),
        new("eco", L.T("Економія"), L.T("Тихо й довго від батареї. Без турбо, перевага E-ядрам, 60 Гц."),
            "\uE8BE", Efficiency, 100, 0, 80, 4, 0, 2, 2, 0, true, 20),
        // quiet: Windows' "best efficiency" overlay made the CPU hotter on AC here (13.5 W vs 9.9 W, measured), so no overlay
        new("quiet", L.T("Тихий"), L.T("Для тексту, браузера й відео: турбо майже не вмикається, процесор холодний, кулери крутяться рідко."),
            "\uE708", BalancedOverlay, 100, 1, 80, 5, 0, 1, 0, 1, false, 20),
        new("balanced", L.T("Збалансований"), L.T("На щодень: у простої тримає процесор прохолодним, під навантаженням дає майже повне турбо."),
            "\uEC49", BalancedOverlay, 100, 2, 60, 5, 1, 1, 0, 1, false, 20),
        new("perf", L.T("Продуктивний"), L.T("Для ігор і важких задач: повне турбо, вищі ліміти потужності, кулери активніше."),
            "\uEC4A", Performance, 100, 2, 15, 5, 1, 0, 0, 2, false, 20),
    ];

    public static Mode Find(string? id) => All.FirstOrDefault(m => m.Id == id) ?? All[3];

    // Own plan, copied from Balanced, so the user's plans stay untouched (and the Power mode slider still works on it).
    public static readonly Guid Scheme = new("4c41f7e1-5a1d-4b55-8e0a-1a9a7e2c0d11");
    static readonly Guid BalancedScheme = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    static readonly Guid PciExpress = new("501a4d13-42af-4429-9fd1-a8218c268e20");
    static readonly Guid Wireless = new("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1");
    static readonly Guid IntelGraphics = new("44f3beca-a7c0-460e-9df2-bb8b99e0cba6");
    static readonly Guid EnergySaver = new("de830923-a562-41af-a086-e3a2c6bad2da");

    public static void Apply(Mode m)
    {
        Originals.RememberPower(Scheme);
        EnsureScheme();
        void Set(Guid sub, string setting, int v, bool acToo = true)
        {
            var s = Scheme; var g = sub; var k = new Guid(setting);
            if (acToo) PowerWriteACValueIndex(IntPtr.Zero, ref s, ref g, ref k, (uint)v);
            PowerWriteDCValueIndex(IntPtr.Zero, ref s, ref g, ref k, (uint)v);
        }
        // "...ec/...ed", "...63/...64": the same setting for P-cores and E-cores (efficiency class 1)
        Set(Processor, "bc5038f7-23e0-4960-96da-33abaf5935ec", m.MaxCpu);
        Set(Processor, "bc5038f7-23e0-4960-96da-33abaf5935ed", m.MaxCpu);
        Set(Processor, "893dee8e-2bef-41e0-89c6-b55d0929964c", 5);
        Set(Processor, "893dee8e-2bef-41e0-89c6-b55d0929964d", 5);
        Set(Processor, "be337238-0d82-4146-a960-4f3749d470c7", NoTurbo ? 0 : m.Boost);
        Set(Processor, "36687f9e-e3a5-4dbf-b1dc-15eb381c6863", m.Epp);
        Set(Processor, "36687f9e-e3a5-4dbf-b1dc-15eb381c6864", m.Epp);
        Set(Processor, "93b8b6dc-0698-4d1c-9ee4-0644e900c85d", m.Sched);
        Set(Processor, "bae08b81-2d5e-4688-ad6a-13243356654b", m.Sched);
        Set(Processor, "94d3a615-a899-4ac5-ae2b-e4d8f634367f", m.Cooling);
        Set(PciExpress, "ee12f906-d277-404b-b6da-e5fa1a576df5", m.Aspm);
        Set(Wireless, "12bbebe6-58d6-4636-95bb-3217ef867c1a", m.Wifi);
        Set(IntelGraphics, "3619c3f2-afb2-4afc-b0e9-e7fef372de36", m.Igpu);
        Set(EnergySaver, "e69653ca-cf7f-4f05-aa73-cb833fa90ad4", m.SaverAt, acToo: false);
        Set(EnergySaver, "13d09884-f74e-474a-a852-b6bde8ad03a8", m.Dim);
        Set(Processor, "ea062031-0e34-4ff1-9b6d-eb1059334028", m.PCores);

        var scheme = Scheme;
        PowerSetActiveScheme(IntPtr.Zero, ref scheme); // re-activating makes Windows reload the values
        PowerSetActiveOverlayScheme(m.Overlay);
        SetRefresh(lowest: m.LowHz);
        Transparency(off: m.Lean);
        Saved = m.Id;
    }

    /// <summary>The "turbo off" switch: overrides every mode's boost with 0 (base clock at most).</summary>
    public static bool NoTurbo { get => Prefs.Bool("NoTurbo"); set => Prefs.SetBool("NoTurbo", value); }

    const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Off: remembers the user's setting and turns transparency off. On: puts their setting back.</summary>
    static void Transparency(bool off)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Personalize);
        int? saved = Prefs.Text("Transparency") is { } t && int.TryParse(t, out var v) ? v : null;
        int now = k.GetValue("EnableTransparency") as int? ?? 1;
        if (off)
        {
            if (saved == null) Prefs.SetText("Transparency", now.ToString()); // the user's own setting, kept once
            if (now == 0) return;
            k.SetValue("EnableTransparency", 0, RegistryValueKind.DWord);
        }
        else if (saved is { } before)
        {
            using (var mine = Registry.CurrentUser.OpenSubKey(@"Software\FuckAcer", writable: true)) mine?.DeleteValue("Transparency", false);
            if (now == before) return;
            k.SetValue("EnableTransparency", before, RegistryValueKind.DWord);
        }
        else return;
        // tell Explorer and open apps to re-read the theme
        SendMessageTimeout(new IntPtr(0xFFFF), 0x1A /* WM_SETTINGCHANGE */, IntPtr.Zero, "ImmersiveColorSet", 2 /* SMTO_ABORTIFHUNG */, 1000, out _);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr wParam, string lParam, int flags, int timeout, out IntPtr result);

    static void EnsureScheme()
    {
        if (Powercfg("/list").Contains(Scheme.ToString(), StringComparison.OrdinalIgnoreCase)) return;
        Powercfg($"/duplicatescheme {BalancedScheme} {Scheme}");
        Powercfg(string.Format("/changename {0} \"Fuck Acer\" \"{1}\"", Scheme, L.T("Керується програмою Fuck Acer")));
    }

    /// <summary>Back to Windows' own Balanced plan; used on uninstall.</summary>
    public static void Remove()
    {
        // each step separately, so one failure doesn't leave the rest undone
        try { Originals.RestorePower(BalancedScheme); } catch { } // the scheme, power mode and refresh rate from before the first install
        try { Powercfg($"/delete {Scheme}"); } catch { }
        try { Transparency(off: false); } catch { }
    }

    public static string? Saved
    {
        get => Registry.CurrentUser.OpenSubKey(@"Software\FuckAcer")?.GetValue("Mode") as string;
        set => Registry.CurrentUser.CreateSubKey(@"Software\FuckAcer").SetValue("Mode", value ?? "");
    }

    static string Powercfg(string args)
    {
        var p = Process.Start(new ProcessStartInfo("powercfg.exe", args)
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return o;
    }
}
