using System.Diagnostics;
using System.Security;
using Microsoft.Win32;

namespace FuckAcer;

/// <summary>Windows integration of an installed copy. The installer (Fuck Acer Setup.exe) copies the exe into the
/// folder the user chose and runs <c>FuckAcer.exe --register ...</c>, so all of it lives here, next to its undo.</summary>
static class Setup
{
    const string Task = "FuckAcer";
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\FuckAcer";
    static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Fuck Acer.lnk");
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Fuck Acer.lnk");

    /// <param name="flags">from the installer: startmenu, desktop, autostart, acer-off</param>
    public static void Register(ICollection<string> flags)
    {
        var exe = Environment.ProcessPath!;
        // an update may untick a shortcut: then the old one goes
        if (flags.Contains("startmenu")) Link(StartMenuLink, exe); else File.Delete(StartMenuLink);
        if (flags.Contains("desktop")) Link(DesktopLink, exe); else File.Delete(DesktopLink);

        using (var k = Registry.LocalMachine.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "Fuck Acer");
            k.SetValue("DisplayIcon", exe);
            k.SetValue("DisplayVersion", System.Windows.Forms.Application.ProductVersion.Split('+')[0]);
            k.SetValue("Publisher", "Fuck Acer");
            k.SetValue("InstallLocation", Path.GetDirectoryName(exe)!);
            k.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024));
        }

        Autostart = flags.Contains("autostart");
        if (flags.Contains("acer-off") && !AcerServices.Keys.Disabled) AcerServices.Keys.Set(disable: true);
    }

    /// <summary>One restore step; a failing one must not stop the rest of the uninstall.</summary>
    static void Try(Action step) { try { step(); } catch { } }

    static void Link(string path, string exe)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var lnk = shell.CreateShortcut(path);
        lnk.TargetPath = exe; lnk.WorkingDirectory = Path.GetDirectoryName(exe); lnk.Description = L.T("Режими живлення та моніторинг ноутбука");
        lnk.Save();
    }

    public static void Uninstall()
    {
        // every step on its own: one that fails must not leave the rest of the laptop half-restored
        Try(() => Autostart = false);
        Try(Modes.Remove);
        // give the laptop its Acer software back: nothing else will answer Fn+F or run Acer Sense once we're gone
        foreach (var group in AcerServices.All)
            try { group.Restore(); } catch { /* a removed or broken service must not stop the uninstall */ }
        // firmware switches back to how they were before the first change; then the screen and Explorer's tray memory
        Try(() => { if (bool.TryParse(Originals.Get("ChargeLimit"), out var limit) && Battery.ChargeLimit != limit) Battery.ChargeLimit = limit; });
        Try(() => { if (Originals.Get("Usb")?.Split(':') is [var on, var floor]) UsbCharge.Set(bool.Parse(on), int.Parse(floor)); });
        Try(BlueLight.Reset);
        Try(TrayMetric.Forget);
        Try(() => File.Delete(StartMenuLink));
        Try(() => File.Delete(DesktopLink));
        Try(() => Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false));
        Try(() => Registry.CurrentUser.DeleteSubKeyTree(@"Software\FuckAcer", false));
    }

    /// <summary>A running exe can't delete itself: cmd does it a moment after we exit (call it last, right before exiting).
    /// Only our file, and the folder only if that leaves it empty — the user may have picked a folder that holds other things.</summary>
    public static void DeleteSelfAfterExit()
    {
        var exe = Environment.ProcessPath!;
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 3 /nobreak >nul & del /f /q \"{exe}\" & rmdir \"{Path.GetDirectoryName(exe)}\"")
        { CreateNoWindow = true, UseShellExecute = false });
    }

    /// <summary>A logon task with highest privileges: starts elevated without a UAC prompt (a Run key can't).</summary>
    public static bool Autostart
    {
        get => Schtasks($"/query /tn {Task}") == 0;
        set
        {
            if (!value) { Schtasks($"/delete /f /tn {Task}"); return; }
            // XML, because plain schtasks /create leaves "don't start on battery" on
            var user = SecurityElement.Escape($"{Environment.UserDomainName}\\{Environment.UserName}");
            var xml = $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>
                  <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
                  <Settings>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <Priority>5</Priority>
                  </Settings>
                  <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(Environment.ProcessPath)}</Command><Arguments>--tray</Arguments></Exec></Actions>
                </Task>
                """;
            var file = Path.Combine(Path.GetTempPath(), "FuckAcer.task.xml");
            File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
            Schtasks($"/create /f /tn {Task} /xml \"{file}\"");
            File.Delete(file);
        }
    }

    static int Schtasks(string args)
    {
        var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.WaitForExit();
        return p.ExitCode;
    }
}
