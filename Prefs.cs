using Microsoft.Win32;

namespace FuckAcer;

/// <summary>User settings in HKCU\Software\FuckAcer (one value each; the uninstaller removes the key).</summary>
static class Prefs
{
    const string Key = @"Software\FuckAcer";

    public static int Int(string name, int fallback) =>
        Registry.CurrentUser.OpenSubKey(Key)?.GetValue(name) is int v ? v : fallback;

    public static void SetInt(string name, int value) => Registry.CurrentUser.CreateSubKey(Key).SetValue(name, value, RegistryValueKind.DWord);

    public static bool Bool(string name, bool fallback = false) => Int(name, fallback ? 1 : 0) != 0;

    public static void SetBool(string name, bool value) => SetInt(name, value ? 1 : 0);

    public static string? Text(string name) => Registry.CurrentUser.OpenSubKey(Key)?.GetValue(name) as string;

    public static void SetText(string name, string value) => Registry.CurrentUser.CreateSubKey(Key).SetValue(name, value);
}
