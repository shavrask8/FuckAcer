using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace FuckAcer;

/// <summary>One extra tray icon that shows a live value as text (like the clock), switched on in Settings.</summary>
sealed class TrayMetric : IDisposable
{
    public readonly string Id, Title;
    /// <summary>Colour of the bar under the number that tells the metrics apart (dark, light taskbar); null = no bar.</summary>
    readonly (Color Dark, Color Light)? mark;
    readonly Forms.NotifyIcon icon = new();
    IntPtr hicon;
    string shown = "";

    /// <summary>The last value and its description, for the hover card.</summary>
    public string Value = "–", Tip = "";

    public TrayMetric(string id, string title, (Color, Color)? mark, Action<Forms.MouseEventArgs> mouse)
    {
        Id = id; Title = title; this.mark = mark;
        icon.MouseUp += (_, e) => mouse(e);
        icon.MouseMove += (_, _) => Hover?.Invoke();
        Sync();
    }

    void Sync() { icon.Visible = On; shown = ""; promoted = false; }

    public bool On
    {
        get => Prefs.Int("Tray_" + Id, 0) == 1;
        set { Prefs.SetInt("Tray_" + Id, value ? 1 : 0); Sync(); }
    }

    /// <summary>Mouse moving over this tray icon (the "all readings" icon opens its card on it).</summary>
    public event Action? Hover;
    bool promoted;

    /// <summary>Windows 11 puts new tray icons in the hidden overflow; Explorer keeps that choice per icon
    /// in HKCU\Control Panel\NotifyIconSettings (exe path + icon id) and applies IsPromoted live.</summary>
    void Promote() => promoted = Promote(icon);

    public static bool Promote(Forms.NotifyIcon icon)
    {
        bool done = false;
        // shortcut: WinForms keeps the icon id in a private field; if it's renamed the icon just stays in the overflow
        if (typeof(Forms.NotifyIcon).GetField("_id", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(icon) is not IConvertible raw) return true; // give up quietly
        int id = raw.ToInt32(null); // int in older WinForms, uint since .NET 10
        using var all = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        foreach (var name in all?.GetSubKeyNames() ?? [])
        {
            using var k = all!.OpenSubKey(name, writable: true);
            if (k?.GetValue("UID") is int uid && uid == id && string.Equals(Expand(k.GetValue("ExecutablePath") as string), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                done = true;
            }
        }
        return done;
    }

    /// <summary>For the uninstall: drops Explorer's remembered entries for our tray icons, as if they never existed.</summary>
    public static void Forget()
    {
        using var all = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", writable: true);
        foreach (var name in all?.GetSubKeyNames() ?? [])
        {
            using (var k = all!.OpenSubKey(name))
                if (!string.Equals(Expand(k?.GetValue("ExecutablePath") as string), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) continue;
            all.DeleteSubKeyTree(name, false);
        }
    }

    /// <summary>Explorer writes paths under known folders as "{folder GUID}\rest" (e.g. Program Files); turn that back into a real path.</summary>
    static string? Expand(string? path)
    {
        if (path is not ['{', ..] || path.IndexOf('}') is not (> 0 and var end) || !Guid.TryParse(path[..(end + 1)], out var folder)) return path;
        if (SHGetKnownFolderPath(folder, 0, IntPtr.Zero, out var root) != 0) return path;
        return root + path[(end + 1)..];
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out string path);

    /// <param name="glyph">true: text is a Segoe Fluent Icons glyph</param>
    /// <param name="value">the value with its unit, for the hover card; null = same as text</param>
    public void Show(string text, string tip, Color? color = null, bool glyph = false, string? value = null)
    {
        Value = value ?? text; Tip = tip;
        icon.Text = tip.Length > 127 ? tip[..127] : tip;
        string key = text + color + glyph + LightTaskbar;
        if (icon.Visible && !promoted) Promote(); // retried until Explorer has written the icon's entry
        if (!icon.Visible || key == shown) return;
        shown = key;

        var old = hicon;
        icon.Icon = Render(text, color ?? Ink, glyph, out hicon);
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    static Color Ink => LightTaskbar ? Color.Black : Color.White;

    /// <summary>The mark for a light or dark background (the hover card follows the app theme, the tray the taskbar's).</summary>
    public Color? MarkOn(bool light) => mark is { } m ? (light ? m.Light : m.Dark) : null;

    public Color? Mark => mark is { } m ? (LightTaskbar ? m.Light : m.Dark) : null;

    public static bool LightTaskbar => Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")
        ?.GetValue("SystemUsesLightTheme") is 1;

    /// <summary>Tray icon side in pixels at the taskbar's DPI (16 at 100 %, 20 at 125 %, 24 at 150 %).</summary>
    public static int IconSize
    {
        get
        {
            uint dpi = GetDpiForWindow(FindWindow("Shell_TrayWnd", null));
            return dpi == 0 ? Forms.SystemInformation.SmallIconSize.Width : GetSystemMetricsForDpi(49 /* SM_CXSMICON */, dpi);
        }
    }

    Icon Render(string text, Color color, bool glyph, out IntPtr handle)
    {
        int size = IconSize;
        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        // a colour bar under the number, in the empty descent of the digits
        int bar = !glyph && Mark != null ? Math.Max(2, size / 8) : 0;
        DrawText(bmp, text, color, glyph, new Rectangle(0, 0, size, size - (bar == 0 ? 0 : bar + 1)));
        if (bar > 0)
            for (int y = size - bar; y < size; y++)
                for (int x = 1; x < size - 1; x++) bmp.SetPixel(x, y, Mark!.Value);
        handle = bmp.GetHicon();
        return Icon.FromHandle(handle);
    }

    // GDI text with whole-pixel font sizes is hinted onto the pixel grid; GDI+ at fractional sizes came out blurry.
    // GDI can't draw onto transparency, so: white on black, then that brightness becomes the alpha of `color`.
    // The biggest size whose inked pixels fit the area wins; the ink is centred in it.
    static void DrawText(Bitmap bmp, string text, Color color, bool glyph, Rectangle area)
    {
        int size = bmp.Width;
        const Forms.TextFormatFlags flags = Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.NoClipping | Forms.TextFormatFlags.SingleLine;
        for (int px = glyph ? size : size + 4; px >= 6; px--)
        {
            using var mask = new Bitmap(size * 2, size * 2);
            using (var g = Graphics.FromImage(mask))
            using (var font = new Font(glyph ? "Segoe Fluent Icons" : "Segoe UI Semibold", px, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                g.Clear(Color.Black);
                Forms.TextRenderer.DrawText(g, text, font, new Point(0, 0), Color.White, Color.Black, flags);
            }
            int l = int.MaxValue, r = -1, tp = int.MaxValue, bt = -1;
            for (int y = 0; y < mask.Height; y++)
                for (int x = 0; x < mask.Width; x++)
                    if (mask.GetPixel(x, y).R > 40) { l = Math.Min(l, x); r = Math.Max(r, x); tp = Math.Min(tp, y); bt = Math.Max(bt, y); }
            if (r < 0) return; // nothing to draw (empty text)
            int w = r - l + 1, h = bt - tp + 1;
            if ((w > area.Width || h > area.Height) && px > 6) continue;
            int ox = area.X + (area.Width - w) / 2 - l, oy = area.Y + (area.Height - h + 1) / 2 - tp;
            for (int y = tp; y <= bt; y++)
                for (int x = l; x <= r; x++)
                {
                    int a = mask.GetPixel(x, y).R, tx = x + ox, ty = y + oy;
                    if (a > 0 && tx >= 0 && ty >= 0 && tx < size && ty < size) bmp.SetPixel(tx, ty, Color.FromArgb(a, color));
                }
            return;
        }
    }




    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        if (hicon != IntPtr.Zero) DestroyIcon(hicon);
    }
}
