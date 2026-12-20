using System.Windows.Threading;

namespace FuckAcer;

/// <summary>A soft cap on CPU package power. Windows offers no watt limit (the real PL1/PL2 live in CPU registers that
/// only a kernel driver can write), so this watches Intel RAPL and moves the allowed CPU frequency up and down to stay under it.
/// It reacts within a couple of seconds, so short spikes go over; the integrated GPU counts toward the package too.</summary>
sealed class PowerCap : IDisposable
{
    public static readonly int[] Choices = [0, 4, 6, 8, 10, 15, 20];
    const int Floor = 400, Ceiling = 4400, Step = 150; // MHz
    static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    static readonly Guid[] MaxFreq = [new("75b0ae3f-bce0-45a7-8c89-c9611c25e100"), new("75b0ae3f-bce0-45a7-8c89-c9611c25e101")]; // P-cores, E-cores
    static readonly Guid[] MaxCores = [new("ea062031-0e34-4ff1-9b6d-eb1059334028"), new("ea062031-0e34-4ff1-9b6d-eb1059334029")]; // CPMAXCORES, CPMAXCORES1
    static readonly int[] CoreSteps = [100, 75, 50, 25, 10]; // % of cores left unparked once the clock is already at Floor

    public static int Watts { get => Prefs.Int("PowerCap", 0) is var w && Choices.Contains(w) ? w : 0; set => Prefs.SetInt("PowerCap", value); }

    readonly Rapl rapl = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    double avg;
    int mhz = -1; // 0 = no frequency limit; -1 = unknown, so the first Limit(0) also clears one left by a crash
    int coreStep = -1; // index into CoreSteps; 0 = the mode's own core setting; -1 = unknown (like mhz)

    public PowerCap()
    {
        timer.Tick += (_, _) => Tick();
        Sync();
    }

    /// <summary>Starts or stops after the setting changes.</summary>
    public void Sync()
    {
        if (Watts > 0) timer.Start();
        else { timer.Stop(); Limit(0); }
    }

    void Tick()
    {
        if (rapl.PackageWatts() is not { } p) return;
        avg = avg == 0 ? p : avg * 0.5 + p * 0.5;
        int cap = Watts, cur = Math.Max(mhz, 0), next = cur;
        if (avg > cap * 1.05)
            // pull down in proportion to the overshoot, at most 30 % a step
            // from the clock it really runs at when we start, so the first steps already bite
            next = (int)Math.Clamp((cur == 0 ? rapl.EffectiveMhz() ?? 2400 : cur) * Math.Max(0.7, cap / avg), Floor, Ceiling);
        else if (avg < cap * 0.85 && cur != 0)
            next = cur + Step >= Ceiling ? 0 : cur + Step; // back to no limit once it stops mattering
        // at the lowest clock the only lever left is parking cores (needed for caps near idle power, like 4 W); undo that first
        if (avg > cap * 1.05 && cur == Floor && coreStep < CoreSteps.Length - 1) { Cores(coreStep + 1); return; }
        if (avg < cap * 0.85 && coreStep > 0) { Cores(coreStep - 1); return; }
        if (next != cur && (next == 0 || Math.Abs(next - cur) >= 50)) Limit(next);
    }

    void Cores(int step)
    {
        coreStep = step;
        int mode = Modes.Find(Modes.Saved).PCores; // never unpark more than the mode itself allows (Ultra keeps 25 %)
        Write(MaxCores, [Math.Min(CoreSteps[step], mode), CoreSteps[step]]);
    }

    void Write(Guid[] settings, int[] values)
    {
        var scheme = Modes.Scheme;
        var sub = Processor;
        for (int i = 0; i < settings.Length; i++)
        {
            var s = settings[i];
            Native.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref s, (uint)values[i]);
            Native.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref s, (uint)values[i]);
        }
        if (Modes.Saved != null) Native.PowerSetActiveScheme(IntPtr.Zero, ref scheme); // makes Windows reload the values
    }

    void Limit(int value)
    {
        if (value == 0 && coreStep != 0) Cores(0);
        if (value == mhz) return;
        mhz = value;
        Write(MaxFreq, [value, value]);
    }

    /// <summary>The frequency the cap holds the CPU to right now, MHz; 0 = not limiting.</summary>
    public int Mhz => Math.Max(mhz, 0);

    public void Dispose() { timer.Stop(); Limit(0); rapl.Dispose(); }
}
