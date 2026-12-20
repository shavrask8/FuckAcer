using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

using FuckAcer;

namespace FuckAcerSetup;

/// <summary>Wizard: welcome → folder → options → copy + register → done. The app does its own Windows
/// registration (<c>FuckAcer.exe --register ...</c>), so install and uninstall live in one place.</summary>
public partial class SetupWindow : Window
{
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\FuckAcer";
    const string AppName = "Fuck Acer";
    readonly FrameworkElement[] pages;
    readonly string? oldDir = Registry.LocalMachine.OpenSubKey(UninstallKey)?.GetValue("InstallLocation") as string;
    int page;
    bool installing, done;

    public SetupWindow()
    {
        InitializeComponent();
        L.Apply(this);
        pages = [WelcomePage, FolderPage, OptionsPage, WorkPage, DonePage];
        using var ico = typeof(SetupWindow).Assembly.GetManifestResourceStream("icon.ico")!;
        var frames = new IconBitmapDecoder(ico, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
        Icon = frames.First(f => f.PixelWidth == 32);
        Logo.Source = frames.MaxBy(f => f.PixelWidth);

        var version = typeof(SetupWindow).Assembly.GetName().Version!;
        Heading.Text = L.F("Встановлення {0} {1}.{2}", AppName, version.Major, version.Minor);
        Folder.Text = oldDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppName);
        if (oldDir != null)
        {
            UpdateNote.Text = L.F("Fuck Acer уже встановлено в «{0}». Його буде оновлено, налаштування збережуться.", oldDir);
            UpdateNote.Visibility = Visibility.Visible;
        }
        AcerBox.Visibility = ServiceExists("AcerQAAgentSvis") || ServiceExists("ASMSvc") ? Visibility.Visible : Visibility.Collapsed;
        if (AcerBox.Visibility != Visibility.Visible) AcerOff.IsChecked = false;
        Show(0);
    }

    static bool ServiceExists(string name) => Run("sc.exe", $"query {name}") != 1060; // ERROR_SERVICE_DOES_NOT_EXIST

    static int Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }

    void Show(int i)
    {
        page = i;
        for (int k = 0; k < pages.Length; k++) pages[k].Visibility = k == i ? Visibility.Visible : Visibility.Collapsed;
        Step.Text = i switch { 0 => L.T("Ласкаво просимо"), 1 => L.T("Крок 1 з 2: папка"), 2 => L.T("Крок 2 з 2: параметри"), 3 => L.T("Встановлення"), _ => L.T("Готово") };
        BackButton.Visibility = i is 1 or 2 ? Visibility.Visible : Visibility.Hidden;
        NextButton.Content = i switch { 2 => oldDir != null ? L.T("Оновити") : L.T("Встановити"), 4 => L.T("Готово"), _ => L.T("Далі") };
        NextButton.IsEnabled = i != 3;
        CancelButton.Visibility = i >= 3 ? Visibility.Hidden : Visibility.Visible;
        if (i == 1) Folder_TextChanged(this, null!);
    }

    /// <summary>Where the exe goes; null with a reason when the text isn't a usable folder.</summary>
    string? TargetDir(out string why)
    {
        why = "";
        var text = Folder.Text.Trim();
        try
        {
            if (!Path.IsPathFullyQualified(text)) { why = L.T("Вкажіть повний шлях, наприклад C:\\Program Files\\Fuck Acer"); return null; }
            var full = Path.GetFullPath(text);
            if (Path.GetPathRoot(full) == full) { why = L.T("Не корінь диска: оберіть або створіть папку"); return null; }
            if (!Directory.Exists(Path.GetPathRoot(full))) { why = L.T("Такого диска немає"); return null; }
            return full;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { why = L.T("Недопустимий шлях"); return null; }
    }

    void Folder_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var dir = TargetDir(out var why);
        if (dir == null) { FolderNote.Text = why; if (page == 1) NextButton.IsEnabled = false; return; }
        var free = new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace / 1024 / 1024;
        FolderNote.Text = L.F("Потрібно близько 2 МБ, вільно {0:N0} МБ.", free);
        if (page == 1) NextButton.IsEnabled = true;
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("Папка для Fuck Acer") };
        if (TargetDir(out _) is { } current && Directory.Exists(Path.GetDirectoryName(current))) dlg.InitialDirectory = Path.GetDirectoryName(current);
        if (dlg.ShowDialog(this) != true) return;
        // like most installers: the program gets its own folder inside the one picked
        var picked = dlg.FolderName;
        Folder.Text = Path.GetFileName(picked.TrimEnd('\\')).Equals(AppName, StringComparison.OrdinalIgnoreCase) ? picked : Path.Combine(picked, AppName);
    }

    void Back_Click(object sender, RoutedEventArgs e) => Show(page - 1);

    void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (installing) { e.Cancel = true; return; } // half a copy is worse than waiting a second
        if (!done && page < 3 && MessageBox.Show(this, L.T("Скасувати встановлення?"), AppName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            e.Cancel = true;
        base.OnClosing(e);
    }

    async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (page < 2) { Show(page + 1); return; }
        if (page == 4)
        {
            if (Launch.IsChecked == true) Process.Start(new ProcessStartInfo(Path.Combine(TargetDir(out _)!, "FuckAcer.exe")) { UseShellExecute = true });
            Close();
            return;
        }

        var dir = TargetDir(out _)!;
        var flags = new List<string>();
        if (StartMenu.IsChecked == true) flags.Add("startmenu");
        if (Desktop.IsChecked == true) flags.Add("desktop");
        if (Autostart.IsChecked == true) flags.Add("autostart");
        if (AcerOff.IsChecked == true) flags.Add("acer-off");

        Show(3);
        installing = true;
        try
        {
            await Task.Run(() => Install(dir, flags, s => Dispatcher.Invoke(() => WorkText.Text = s)));
            DoneText.Text = oldDir != null ? L.T("Fuck Acer оновлено.") : L.T("Fuck Acer встановлено.");
            DoneDetails.Text = L.F("Папка: {0}\nВидалити можна в «Параметри → Програми → Інстальовані програми».", dir);
        }
        catch (Exception ex)
        {
            DoneText.Text = L.T("Не вдалося встановити.");
            DoneDetails.Text = ex.Message;
            Launch.IsChecked = false;
            Launch.Visibility = Visibility.Collapsed;
        }
        installing = false;
        done = true;
        Show(4);
    }

    void Install(string dir, List<string> flags, Action<string> say)
    {
        say(L.T("Закриваю запущену копію…"));
        if (EventWaitHandle.TryOpenExisting("FuckAcer.exit", out var exit)) using (exit) exit.Set();
        foreach (var p in Process.GetProcessesByName("FuckAcer"))
            using (p) if (!p.WaitForExit(5000)) p.Kill();

        say(L.T("Копіюю файли…"));
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "FuckAcer.exe");
        using (var src = typeof(SetupWindow).Assembly.GetManifestResourceStream("app.exe")!)
        using (var dst = File.Create(exe))
            src.CopyTo(dst);

        // moved to a new folder: the old copy goes (only our file, the folder only if that empties it)
        if (oldDir != null && !string.Equals(Path.GetFullPath(oldDir).TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.Delete(Path.Combine(oldDir, "FuckAcer.exe"));
                if (Directory.Exists(oldDir) && !Directory.EnumerateFileSystemEntries(oldDir).Any()) Directory.Delete(oldDir);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        say(L.T("Реєструю в Windows…"));
        int code = Run(exe, "--register " + string.Join(' ', flags));
        if (code != 0) throw new InvalidOperationException(L.F("Програма не змогла зареєструватися (код {0}).", code));
    }
}
