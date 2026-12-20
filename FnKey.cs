using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;

namespace FuckAcer;

/// <summary>Catches the Acer Fn+F mode key. The keyboard sends it as extended scan code E0 67 (VK 0xA8)
/// and only a key-up, no key-down. Only the built-in Acer keyboard counts (ACPI id 1025xxxx), so a
/// "Browser Refresh" key on an external keyboard, which can map to the same code, doesn't switch modes.
/// Read through Raw Input: Acer's driver stack hides it from low-level hooks. Raw Input can't swallow it,
/// so Acer's own software still sees it. Only this one code is looked at.</summary>
sealed class FnKey
{
    [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[]? data, ref uint size, uint header);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(IntPtr h, uint cmd, System.Text.StringBuilder? name, ref uint size);
    readonly Dictionary<IntPtr, bool> acerKeyboard = [];

    bool IsAcerKeyboard(IntPtr device)
    {
        if (acerKeyboard.TryGetValue(device, out var yes)) return yes;
        uint n = 0;
        GetRawInputDeviceInfo(device, 0x20000007 /* RIDI_DEVICENAME */, null, ref n);
        var name = new System.Text.StringBuilder((int)n + 1);
        GetRawInputDeviceInfo(device, 0x20000007, name, ref n);
        return acerKeyboard[device] = name.ToString().Contains("ACPI#1025", StringComparison.OrdinalIgnoreCase);
    }

    const int WM_INPUT = 0xFF;
    const uint RIDEV_INPUTSINK = 0x100, RIDEV_REMOVE = 0x1;
    readonly HwndSource window;
    readonly Action pressed;
    bool enabled;

    public FnKey(HwndSource window, Action pressed)
    {
        this.window = window;
        this.pressed = pressed;
        window.AddHook(WndProc);
        Enabled = On;
    }

    public static bool On
    {
        get => Registry.CurrentUser.OpenSubKey(@"Software\FuckAcer")?.GetValue("FnF") is not 0; // on by default
        set => Registry.CurrentUser.CreateSubKey(@"Software\FuckAcer").SetValue("FnF", value ? 1 : 0);
    }

    public bool Enabled
    {
        get => enabled;
        set
        {
            // keyboard (usage page 1, usage 6); INPUTSINK: also while the window is hidden in the tray
            var d = new[] { new RAWINPUTDEVICE { Page = 1, Usage = 6, Flags = value ? RIDEV_INPUTSINK : RIDEV_REMOVE, Target = value ? window.Handle : IntPtr.Zero } };
            if (RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>())) enabled = value;
        }
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_INPUT || !enabled) return IntPtr.Zero;
        int header = IntPtr.Size == 8 ? 24 : 16;
        uint size = 0;
        GetRawInputData(lParam, 0x10000003 /* RID_INPUT */, null, ref size, (uint)header);
        var b = new byte[size];
        if (GetRawInputData(lParam, 0x10000003, b, ref size, (uint)header) != size || BitConverter.ToUInt32(b, 0) != 1 /* keyboard */) return IntPtr.Zero;

        // RAWKEYBOARD after the header: MakeCode, Flags, Reserved, VKey
        ushort make = BitConverter.ToUInt16(b, header), flags = BitConverter.ToUInt16(b, header + 2);
        // E0 67 key-up (RI_KEY_E0 | RI_KEY_BREAK) from the built-in keyboard
        if (make == 0x67 && (flags & 3) == 3 && IsAcerKeyboard(new IntPtr(BitConverter.ToInt64(b, 8)))) pressed();
        return IntPtr.Zero;
    }
}
