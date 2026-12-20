namespace FuckAcer;

/// <summary>Learns how much each mode draws from the battery (watt-seconds over seconds, saved per mode),
/// so a mode card can say how long a full charge lasts in it.</summary>
static class ModeStats
{
    static readonly Dictionary<string, (double ws, double s)> all = [];
    static DateTime last = DateTime.MinValue, saved = DateTime.UtcNow;

    static (double ws, double s) Load(string id)
    {
        if (all.TryGetValue(id, out var v)) return v;
        var t = Prefs.Text("Stat_" + id)?.Split(';');
        v = t is [var a, var b] && double.TryParse(a, System.Globalization.CultureInfo.InvariantCulture, out var ws)
            && double.TryParse(b, System.Globalization.CultureInfo.InvariantCulture, out var s) ? (ws, s) : (0, 0);
        return all[id] = v;
    }

    /// <summary>Feed every reading. Counts only time on battery; a gap over 30 s (sleep, a pause) isn't counted.</summary>
    public static void Add(Mode? mode, double? watts)
    {
        var now = DateTime.UtcNow;
        double dt = (now - last).TotalSeconds;
        last = now;
        if (mode == null || watts is not < 0 || dt is <= 0 or > 30) return;
        var (ws, s) = Load(mode.Id);
        all[mode.Id] = (ws - watts.Value * dt, s + dt);
        if ((now - saved).TotalSeconds > 60) Save();
    }

    public static void Save()
    {
        saved = DateTime.UtcNow;
        foreach (var (id, (ws, s)) in all)
            Prefs.SetText("Stat_" + id, FormattableString.Invariant($"{ws:0.#};{s:0}"));
    }

    /// <summary>Average draw in the mode, once there are at least 3 minutes of it on battery.</summary>
    public static double? AvgWatts(Mode m) => Load(m.Id) is var (ws, s) && s >= 180 ? ws / s : null;
}

/// <summary>The last hour of readings, for the charts.</summary>
sealed class History
{
    public readonly record struct Point(DateTime At, double? CpuTemp, double? GpuTemp, double? BatteryWatts, double? CpuWatts, double Battery);
    readonly Queue<Point> points = new();
    public static readonly TimeSpan Span = TimeSpan.FromHours(1);

    public void Add(Reading r)
    {
        var now = DateTime.Now;
        points.Enqueue(new Point(now, r.CpuTemp, r.GpuTemp is 0 ? null : r.GpuTemp, r.Watts is < 0 ? -r.Watts : null, r.CpuWatts, r.Battery));
        while (points.Count > 0 && now - points.Peek().At > Span) points.Dequeue();
    }

    public IReadOnlyCollection<Point> Points => points;
}
