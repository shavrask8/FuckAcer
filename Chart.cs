using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace FuckAcer;

/// <summary>Line chart of the last hour: one unit per chart (one y axis), 2 px lines, a recessive grid,
/// the latest value written at each line's end, and a crosshair with the values under the pointer.</summary>
sealed class Chart : FrameworkElement
{
    public sealed record Series(string Name, Func<History.Point, double?> Value, int Slot);

    public IReadOnlyList<Series> Lines { get; init; } = [];
    public string Unit { get; init; } = "";
    public string Format { get; init; } = "0";
    /// <summary>Axis never shrinks below this span (so 41→42 °C isn't drawn as a cliff).</summary>
    public double MinSpan { get; init; } = 10;
    public double? Floor { get; init; }
    public double? Ceiling { get; init; }

    IReadOnlyCollection<History.Point> data = [];
    Point? pointer;

    // validated categorical slots (dataviz palette): blue, orange — light and dark steps
    static readonly Color[] Light = [Color.FromRgb(0x25, 0x7d, 0xe0), Color.FromRgb(0xf4, 0x72, 0x30)];
    static readonly Color[] Dark = [Color.FromRgb(0x33, 0x8c, 0xed), Color.FromRgb(0xe7, 0x66, 0x24)];

    public static bool DarkTheme => Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")
        ?.GetValue("AppsUseLightTheme") is 0;

    public static Brush SlotBrush(int slot) { var b = new SolidColorBrush((DarkTheme ? Dark : Light)[slot]); b.Freeze(); return b; }

    public Chart() { Height = 150; Cursor = Cursors.Cross; }

    public void Show(IReadOnlyCollection<History.Point> points) { data = points; InvalidateVisual(); }

    protected override void OnMouseMove(MouseEventArgs e) { pointer = e.GetPosition(this); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { pointer = null; InvalidateVisual(); }

    Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    FormattedText Text(string s, Brush b, double size = 11) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text"), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        var ink = Res("TextFillColorSecondaryBrush", Brushes.Gray);
        var strong = Res("TextFillColorPrimaryBrush", Brushes.White);
        var grid = new Pen(Res("DividerStrokeColorDefaultBrush", Brushes.DimGray), 1);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // whole area takes the pointer

        const double left = 36, right = 52, top = 8, bottom = 20;
        var plot = new Rect(left, top, Math.Max(10, ActualWidth - left - right), Math.Max(10, ActualHeight - top - bottom));
        var now = DateTime.Now;
        double X(DateTime t) => plot.Left + plot.Width * (1 - (now - t).TotalSeconds / History.Span.TotalSeconds);

        var values = data.SelectMany(p => Lines.Select(l => l.Value(p))).OfType<double>().ToList();
        if (values.Count < 2)
        {
            var wait = Text(L.T("Збираю дані… графік з'явиться за хвилину"), ink, 12);
            dc.DrawText(wait, new Point(plot.Left + (plot.Width - wait.Width) / 2, plot.Top + (plot.Height - wait.Height) / 2));
            return;
        }

        double lo = Floor ?? values.Min(), hi = Ceiling ?? values.Max();
        if (hi - lo < MinSpan) { double mid = (hi + lo) / 2; lo = mid - MinSpan / 2; hi = mid + MinSpan / 2; if (Floor is { } f && lo < f) { hi += f - lo; lo = f; } }
        double step = NiceStep((hi - lo) / 3);
        lo = Math.Floor(lo / step) * step; hi = Math.Ceiling(hi / step) * step;
        double Y(double v) => plot.Bottom - (v - lo) / (hi - lo) * plot.Height;

        // grid + y labels
        for (double v = lo; v <= hi + step / 2; v += step)
        {
            double y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var t = Text(v.ToString(step < 1 ? "0.0" : "0"), ink);
            dc.DrawText(t, new Point(plot.Left - 6 - t.Width, y - t.Height / 2));
        }
        foreach (var (label, back) in new[] { (L.T("−60 хв"), 60), (L.T("−30 хв"), 30), (L.T("зараз"), 0) })
        {
            var t = Text(label, ink);
            double x = X(now.AddMinutes(-back)) - (back == 60 ? 0 : back == 0 ? t.Width : t.Width / 2);
            dc.DrawText(t, new Point(x, plot.Bottom + 4));
        }

        // lines, broken where a value is missing
        dc.PushClip(new RectangleGeometry(new Rect(plot.Left, 0, plot.Width + 1, ActualHeight)));
        var ends = new List<(double y, string text)>();
        foreach (var line in Lines)
        {
            var pen = new Pen(SlotBrush(line.Slot), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                bool open = false;
                foreach (var p in data)
                {
                    if (line.Value(p) is not { } v) { open = false; continue; }
                    var pt = new Point(X(p.At), Y(v));
                    if (!open) { g.BeginFigure(pt, false, false); open = true; } else g.LineTo(pt, true, true);
                }
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
            if (data.LastOrDefault(p => line.Value(p) is not null) is { } lastP && line.Value(lastP) is { } lastV)
                ends.Add((Y(lastV), lastV.ToString(Format) + " " + Unit));
        }
        dc.Pop();

        // latest values at the right end, nudged apart so they never overlap (text ink, not series colour)
        ends.Sort((a, b) => a.y.CompareTo(b.y));
        for (int i = 1; i < ends.Count; i++) if (ends[i].y - ends[i - 1].y < 14) ends[i] = (ends[i - 1].y + 14, ends[i].text);
        foreach (var (y, text) in ends) { var t = Text(text, strong); dc.DrawText(t, new Point(plot.Right + 6, y - t.Height / 2)); }

        // crosshair + readout
        if (pointer is { } m && plot.Contains(m) && data.Count > 0)
        {
            var at = data.MinBy(p => Math.Abs(X(p.At) - m.X));
            double x = Math.Round(X(at.At)) + 0.5;
            dc.DrawLine(new Pen(ink, 1) { DashStyle = DashStyles.Dot }, new Point(x, plot.Top), new Point(x, plot.Bottom));
            var rows = new List<string> { at.At.ToString("HH:mm:ss") };
            foreach (var line in Lines)
                if (line.Value(at) is { } v)
                {
                    var c = new Point(x, Y(v));
                    dc.DrawEllipse(Res("CardBackgroundFillColorDefaultBrush", Brushes.Black), new Pen(SlotBrush(line.Slot), 2), c, 4, 4);
                    rows.Add($"{line.Name}: {v.ToString(Format)} {Unit}");
                }
            var tip = Text(string.Join("\n", rows), strong, 12);
            var box = new Rect(x + 10, plot.Top + 4, tip.Width + 16, tip.Height + 10);
            if (box.Right > ActualWidth - 2) box.X = x - 10 - box.Width;
            dc.DrawRoundedRectangle(Res("SolidBackgroundFillColorBaseBrush", Brushes.Black), new Pen(Res("SurfaceStrokeColorFlyoutBrush", Brushes.Gray), 1), box, 6, 6);
            dc.DrawText(tip, new Point(box.X + 8, box.Y + 5));
        }
    }

    static double NiceStep(double raw)
    {
        double mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(raw, 1e-9))));
        double n = raw / mag;
        return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10) * mag;
    }
}
