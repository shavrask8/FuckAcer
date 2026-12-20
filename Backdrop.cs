using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace FuckAcer;

/// <summary>The real Windows 11 Mica behind a window, drawn by DWM, like the Settings app. It follows "Transparency effects":
/// off there means the plain theme colour here too (DWM already drops Mica in battery saver and for inactive windows).</summary>
static class Backdrop
{
    static readonly List<Window> windows = [];

    public static void Follow(Window w)
    {
        if (windows.Count == 0)
            SystemEvents.UserPreferenceChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(() => { foreach (var x in windows) Apply(x); });
        windows.Add(w);
        w.Closed += (_, _) => windows.Remove(w);
        Apply(w);
    }

    static bool TransparencyOn => Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")?.GetValue("EnableTransparency") is not 0;

    static void Apply(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero || HwndSource.FromHwnd(h) is not { } src) return;
        bool mica = TransparencyOn;
        int type = mica ? 2 /* DWMSBT_MAINWINDOW */ : 1 /* DWMSBT_NONE */;
        if (DwmSetWindowAttribute(h, 38 /* DWMWA_SYSTEMBACKDROP_TYPE */, ref type, sizeof(int)) != 0) return; // before Windows 11 22H2: stay solid
        if (mica)
        {
            src.CompositionTarget.BackgroundColor = Colors.Transparent;
            w.Background = Brushes.Transparent;
            var all = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(h, ref all);
        }
        else
        {
            var none = new MARGINS();
            DwmExtendFrameIntoClientArea(h, ref none);
            w.SetResourceReference(Control.BackgroundProperty, "ApplicationBackgroundBrush"); // the theme's solid window colour
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
}
