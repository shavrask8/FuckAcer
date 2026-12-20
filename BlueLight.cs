using System.Runtime.InteropServices;

namespace FuckAcer;

/// <summary>Acer's "Bluelight Shield": warms the screen by lowering blue (and a little green) in the display's gamma ramp.</summary>
static class BlueLight
{
    public static readonly string[] Levels = [L.T("Вимкнено"), L.T("Слабкий"), L.T("Середній"), L.T("Сильний")];
    static readonly (double G, double B)[] Gains = [(1, 1), (0.95, 0.85), (0.9, 0.72), (0.84, 0.6)];

    public static int Level { get => Math.Clamp(Prefs.Int("BlueLight", 0), 0, 3); set { Prefs.SetInt("BlueLight", value); Apply(); } }

    /// <summary>Sets the ramp for the current level; false if Windows refused (it limits how far a ramp may bend).</summary>
    public static bool Apply() => Ramp(Level);

    /// <summary>Back to a neutral screen (on exit), keeping the saved level for next time.</summary>
    public static void Reset() => Ramp(0);

    static bool Ramp(int level)
    {
        var (g, b) = Gains[level];
        var ramp = new ushort[3 * 256];
        for (int i = 0; i < 256; i++)
        {
            ushort v = (ushort)(i * 257);
            ramp[i] = v;
            ramp[256 + i] = (ushort)(v * g);
            ramp[512 + i] = (ushort)(v * b);
        }
        IntPtr dc = GetDC(IntPtr.Zero);
        try { return SetDeviceGammaRamp(dc, ramp); }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, ushort[] ramp);
}
