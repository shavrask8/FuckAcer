using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace FuckAcer;

public partial class MainWindow : Window
{
    readonly Task<Sensors> sensors = Task.Run(() => new Sensors()); // WMI setup takes ~1 s: keep it off the launch path
    readonly DispatcherTimer poll = new();
    readonly Forms.NotifyIcon tray;
    readonly ContextMenu menu = new();
    readonly TrayPanel panel;
    readonly HoverCard card = new();
    string CardTitle => L.F("Fuck Acer · {0}", current?.Name ?? L.T("режим не обрано"));
    readonly List<RadioButton> options = [];
    readonly List<TrayMetric> metrics = [];
    TrayMetric Metric(string id) => metrics.First(m => m.Id == id);
    FnKey fnKey = null!; // needs the window handle: made in OnSourceInitialized
    readonly ModeFlyout flyout = new();
    readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly History history = new();
    readonly Chart tempChart, powerChart, chargeChart;
    readonly FrameworkElement[] pages;
    Mode? target;  // where Fn+F presses have got to; applied once they stop
    Mode? queued;  // asked for while another mode was still being applied
    Mode? current = Modes.Saved is { Length: > 0 } id ? Modes.Find(id) : null;
    Reading? last;
    BatteryHealth? health;
    bool? lastOnline;     // power source at the previous reading (null: no reading yet)
    Mode? rescuedFrom;    // the mode the rescue replaced; null when no rescue is active
    bool busy, exiting, reading, toldAboutTray, loadingSettings = true;

    public MainWindow()
    {
        InitializeComponent();
        L.Apply(this); // XAML is written in Ukrainian
        using var ico = typeof(MainWindow).Assembly.GetManifestResourceStream("icon.ico")!;
        var frames = new IconBitmapDecoder(ico, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
        Icon = frames.First(f => f.PixelWidth == 32);
        Logo.Source = frames.MaxBy(f => f.PixelWidth);
        pages = [HomePage, ChartsPage, BatteryPage, AutoPage, CarePage, SettingsPage];

        foreach (var m in Modes.All)
        {
            var rb = new RadioButton { Style = (Style)FindResource("ModeOption"), DataContext = m, GroupName = "mode", Tag = m };
            System.Windows.Automation.AutomationProperties.SetName(rb, m.Name);
            System.Windows.Automation.AutomationProperties.SetHelpText(rb, m.Desc);
            rb.Click += (_, _) => Choose(m);
            options.Add(rb);
            ModeList.Children.Add(rb);
        }

        tempChart = new Chart { Unit = "°C", MinSpan = 20, Lines = [new(L.T("Процесор"), p => p.CpuTemp, 0), new(L.T("Відеокарта"), p => p.GpuTemp, 1)] };
        powerChart = new Chart { Unit = L.T("Вт"), Format = "0.0", MinSpan = 5, Floor = 0, Lines = [new(L.T("Від батареї"), p => p.BatteryWatts, 0), new(L.T("Процесор"), p => p.CpuWatts, 1)] };
        chargeChart = new Chart { Unit = "%", Floor = 0, Ceiling = 100, Lines = [new(L.T("Заряд"), p => p.Battery, 0)] };
        TempChartHost.Content = tempChart; PowerChartHost.Content = powerChart; ChargeChartHost.Content = chargeChart;
        Legend(TempLegend, tempChart); Legend(PowerLegend, powerChart);
        // light/dark switched in Windows while we run: the Fluent controls follow by themselves, our own colours are redrawn
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)) return;
            Dispatcher.BeginInvoke(() =>
            {
                Legend(TempLegend, tempChart); Legend(PowerLegend, powerChart);
                foreach (var c in new[] { tempChart, powerChart, chargeChart }) c.InvalidateVisual();
                foreach (var paint in repaint) paint();
                if (last is { } r) { ShowTray(r); ShowPages(r); }
            });
        };

        AcMode.ItemsSource = Modes.All; DcMode.ItemsSource = Modes.All;
        RescueLevel.ItemsSource = new[] { 10, 15, 20, 25, 30 }.Select(v => $"{v}%").ToList();
        LoadSettings();

        // the .ico frame that matches the tray exactly, so Windows doesn't rescale it
        tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(typeof(MainWindow).Assembly.GetManifestResourceStream("icon.ico")!, TrayMetric.IconSize, TrayMetric.IconSize), Text = "Fuck Acer", Visible = true };
        panel = new TrayPanel(Choose, ShowMain);
        BuildTray();
        BuildTrayMetrics();

        settle.Tick += (_, _) => { settle.Stop(); if (target is { } t) { target = null; Choose(t); } };
        ShowMode();
        poll.Tick += (_, _) => Refresh_();
        // react to plugging in / pulling out at once, not at the next poll
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.StatusChange) Dispatcher.BeginInvoke(Refresh_);
            if (e.Mode == PowerModes.Resume && BlueLight.Level > 0) BlueLight.Apply(); // the driver resets the ramp after sleep
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => { if (BlueLight.Level > 0) BlueLight.Apply(); };
        if (BlueLight.Level > 0) BlueLight.Apply();
        LoadHealth();
    }

    static void Legend(StackPanel host, Chart chart)
    {
        host.Children.Clear();
        foreach (var l in chart.Lines)
            host.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0),
                Children =
                {
                    new Border { Width = 14, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Chart.SlotBrush(l.Slot), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) },
                    new TextBlock { Text = l.Name, Style = (Style)Application.Current.FindResource("Note") },
                }
            });
    }

    // ---------- navigation and hints ----------

    void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (pages == null || Nav.SelectedIndex < 0) return;
        for (int i = 0; i < pages.Length; i++) pages[i].Visibility = i == Nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = ((ListBoxItem)Nav.SelectedItem).Content as string;
        Scroller.ScrollToTop();
        if (last is { } r) ShowPages(r);
        if (CarePage.IsVisible) LoadCare();
    }

    void Help_Click(object sender, RoutedEventArgs e)
    {
        var help = (Style)FindResource("Help");
        var show = HelpButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        foreach (var tb in Descendants(this).OfType<TextBlock>().Where(t => t.Style == help)) tb.Visibility = show;
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    // ---------- tray ----------

    void BuildTray()
    {
        foreach (var m in Modes.All)
        {
            var item = new MenuItem { Header = m.Name, Tag = m, Icon = new TextBlock { Text = m.Glyph, Style = (Style)FindResource("Glyph"), FontSize = 16 } };
            item.Click += (_, _) => Choose(m);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var open = new MenuItem { Header = L.T("Відкрити Fuck Acer") }; open.Click += (_, _) => ShowMain(); menu.Items.Add(open);
        var quit = new MenuItem { Header = L.T("Вихід") }; quit.Click += (_, _) => ExitApp(); menu.Items.Add(quit);
        tray.MouseUp += (_, e) => TrayMouse(e);
        card.Opened += () => { card.Fill(CardTitle, metrics); poll.Interval = TimeSpan.FromSeconds(2); Refresh_(); };
        card.Dismissed += () => { if (!IsVisible && !panel.IsVisible) poll.Interval = HiddenPoll; };
    }

    void TrayMouse(Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            panel.Toggle();
            if (panel.IsVisible) { poll.Interval = TimeSpan.FromSeconds(2); Refresh_(); }
        }
        else if (e.Button == Forms.MouseButtons.Right)
        {
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
            // a popup only closes on click-away when its window is in the foreground
            if (PresentationSource.FromVisual(menu) is HwndSource src) SetForegroundWindow(src.Handle);
        }
    }

    /// <summary>Extra tray icons with live numbers; each has a switch in Settings.</summary>
    readonly List<Action> repaint = [];

    void BuildTrayMetrics()
    {
        static (System.Drawing.Color, System.Drawing.Color) C(int dark, int light) => (System.Drawing.Color.FromArgb(dark | unchecked((int)0xFF000000)), System.Drawing.Color.FromArgb(light | unchecked((int)0xFF000000)));
        foreach (var (id, title, mark, sample) in new (string, string, (System.Drawing.Color, System.Drawing.Color)?, string)[] {
            ("all", L.T("Усі показники при наведенні"), null, ""), // one icon; hovering it opens the card with every reading
            ("mode", L.T("Поточний режим"), null, ""), // its own glyph says what it is
            ("cpu", L.T("Температура процесора, °C"), C(0x4CC2FF, 0x005FB8), "67"),
            ("gpu", L.T("Температура відеокарти, °C"), C(0x6CCB5F, 0x107C10), "48"),
            ("watts", L.T("Споживання від батареї, Вт"), C(0xFCE100, 0x8F6A00), "8,4"),
            ("cpuw", L.T("Потужність процесора, Вт"), C(0xFF8C00, 0xC24E00), "12"),
            ("fan1", L.T("Кулер процесора, тис. об/хв"), C(0x5FE0D0, 0x00796B), "2,8"),
            ("fan2", L.T("Кулер відеокарти, тис. об/хв"), C(0xB8D96B, 0x5C7A00), "3,1"),
            ("left", L.T("Залишок заряду, год"), C(0xC89BFF, 0x8836C6), "3,2"),
            ("battery", L.T("Заряд батареї, %"), C(0xFF7AB8, 0xBF0077), "86") })
        {
            // "all": a tap (left click) opens the card too, the right click is the usual menu
            var m = new TrayMetric(id, title, mark, id == "all" ? e => { if (e.Button == Forms.MouseButtons.Left) card.Hover(); else TrayMouse(e); } : TrayMouse);
            if (id == "all") m.Hover += card.Hover;
            metrics.Add(m);
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // the same colour mark as under the tray number and in the hover card
            if (m.MarkOn(false) != null)
            {
                var bar = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(8, 0, 21, 0), VerticalAlignment = VerticalAlignment.Center };
                void Paint() { var c = m.MarkOn(!Chart.DarkTheme)!.Value; bar.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(c.R, c.G, c.B)); }
                Paint();
                repaint.Add(Paint); // the page follows the app theme, so the light/dark variant of the colour follows it too
                label.Children.Add(bar);
            }
            else label.Children.Add(new TextBlock { Text = id == "all" ? "\uE9D9" : "\uEC4A", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons"), FontSize = 16, Width = 32, TextAlignment = TextAlignment.Left, Margin = new Thickness(0, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("BodyTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(label);
            var sw = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = m.On };
            System.Windows.Automation.AutomationProperties.SetName(sw, L.T("Показувати в треї: ") + title);
            sw.Click += (_, _) => { m.On = sw.IsChecked == true; Refresh_(); };
            Grid.SetColumn(sw, 1);
            row.Children.Add(sw);
            TrayOptions.Children.Add(row);
        }
    }

    // hidden in the tray: refresh often only when the tray shows numbers
    // every reading wakes the laptop's controller, so in Ultra the app itself looks less often
    TimeSpan HiddenPoll => TimeSpan.FromSeconds((metrics.Any(m => m.On), current?.Id == "ultra") switch
    {
        (true, false) => 3, (true, true) => 8, (false, false) => 10, (false, true) => 20,
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

    // ---------- window life ----------

    /// <summary>Called once at start: puts the saved mode back (Windows may have reset the refresh rate or slider).</summary>
    public async void Restore()
    {
        if (current is { } m) await Apply(m, quiet: true);
    }

    public void StartInTray() { poll.Interval = HiddenPoll; poll.Start(); Refresh_(); }

    public void ShowMain()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        // a launcher can ask for "start minimized" (STARTUPINFO); WPF doesn't see that state
        var hwnd = new WindowInteropHelper(this).Handle;
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);
        Activate();
        poll.Interval = TimeSpan.FromSeconds(2); poll.Start();
        Refresh_();
    }

    public void ExitApp()
    {
        exiting = true;
        ModeStats.Save();
        tray.Visible = false;
        tray.Dispose();
        foreach (var m in metrics) m.Dispose();
        if (BlueLight.Level > 0) BlueLight.Reset();
        powerCap.Dispose(); // no frequency limit left behind once we're gone
        Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!exiting)
        {
            e.Cancel = true;
            Hide();
            poll.Interval = HiddenPoll;
            if (!toldAboutTray)
            {
                tray.ShowBalloonTip(3000, L.T("Fuck Acer працює у треї"), L.T("Режим лишається увімкненим. Вийти — правою кнопкою на іконці."), Forms.ToolTipIcon.None);
                toldAboutTray = true;
            }
        }
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Backdrop.Follow(this);
        fnKey = new FnKey(HwndSource.FromHwnd(new WindowInteropHelper(this).Handle), NextMode);
        FnF.IsChecked = fnKey.Enabled;
        NoTurbo.IsChecked = Modes.NoTurbo;
        CapBox.ItemsSource = PowerCap.Choices.Select(w => w == 0 ? L.T("Вимкнено") : L.F("{0} Вт", w)).ToList();
        CapBox.SelectedIndex = Array.IndexOf(PowerCap.Choices, PowerCap.Watts);
    }

    // ---------- settings ----------

    async void LoadSettings()
    {
        AutoPower.IsChecked = Prefs.Bool("AutoPower");
        AcMode.SelectedItem = Modes.Find(Prefs.Text("AcMode") ?? "balanced");
        DcMode.SelectedItem = Modes.Find(Prefs.Text("DcMode") ?? "eco");
        Rescue.IsChecked = Prefs.Bool("Rescue");
        RescueLevel.SelectedItem = $"{Prefs.Int("RescueAt", 20)}%";
        ShowAutoRows();
        Lang.ItemsSource = L.Languages.Select(l => l.Name).ToList();
        Lang.SelectedIndex = Array.FindIndex(L.Languages, l => l.Code == L.Code);
        Blue.ItemsSource = BlueLight.Levels;
        Blue.SelectedIndex = BlueLight.Level;
        UsbFloor.ItemsSource = UsbFloors.Select(f => L.F("поріг {0}%", f)).ToList();
        loadingSettings = false;

        if (await Task.Run(UsbCharge.Get) is { } usb)
        {
            loadingSettings = true;
            UsbOn.IsChecked = usb.On;
            UsbFloor.SelectedIndex = Math.Max(0, Array.IndexOf(UsbFloors, usb.Floor) is var i and >= 0 ? i : 2);
            UsbFloor.IsEnabled = usb.On;
            UsbRow.Visibility = Visibility.Visible;
            loadingSettings = false;
        }

        Autostart.IsChecked = await Task.Run(() => Setup.Autostart);
        foreach (var (row, box, group) in new[] { (AcerRow, AcerOff, AcerServices.Keys), (AcerRestRow, AcerRestOff, AcerServices.Rest) })
        {
            var acer = await Task.Run(() => (exist: group.Exist, off: group.Disabled));
            row.Visibility = acer.exist ? Visibility.Visible : Visibility.Collapsed;
            box.IsChecked = acer.off;
        }
        var limit = await Task.Run(() => Battery.ChargeLimit);
        LimitRow.Visibility = limit == null ? Visibility.Collapsed : Visibility.Visible;
        ChargeLimit.IsChecked = limit == true;
    }

    void ShowAutoRows()
    {
        AutoPowerModes.IsEnabled = AutoPower.IsChecked == true;
        RescueLevelRow.IsEnabled = Rescue.IsChecked == true;
    }

    static readonly int[] UsbFloors = [10, 20, 30];

    async void Usb_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingSettings || UsbFloor.SelectedIndex < 0) return;
        bool on = UsbOn.IsChecked == true;
        int floor = UsbFloors[UsbFloor.SelectedIndex];
        UsbFloor.IsEnabled = on;
        try { await Task.Run(() => UsbCharge.Set(on, floor)); Say(on ? L.F("USB-заряджання увімкнено, поріг {0}%", floor) : L.T("USB-заряджання вимкнено")); }
        catch (Exception ex) { Say(L.T("USB-заряджання: ") + ex.Message); }
    }

    void Lang_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loadingSettings || Lang.SelectedIndex < 0) return;
        var code = L.Languages[Lang.SelectedIndex].Code;
        if (code == L.Code) return;
        Prefs.SetText("Language", code);
        if (MessageBox.Show(this, L.T("Перезапустити Fuck Acer зараз, щоб змінити мову?"), "Fuck Acer", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        System.Diagnostics.Process.Start(Environment.ProcessPath!, "--restarted");
        ExitApp();
    }

    void Blue_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loadingSettings || Blue.SelectedIndex < 0) return;
        BlueLight.Level = Blue.SelectedIndex;
    }

    // ---------- care (Acer Care Center's jobs) ----------

    bool careLoaded;
    readonly Dictionary<string, (CheckBox Box, TextBlock Size)> junk = [];

    async void LoadCare()
    {
        if (careLoaded) return;
        careLoaded = true;
        var info = await Task.Run(Care.SystemInfo);
        int row = 0;
        foreach (var (label, value) in info)
        {
            SysInfo.RowDefinitions.Add(new RowDefinition());
            var l = new TextBlock { Text = label, Style = (Style)FindResource("Note"), Margin = new Thickness(0, 4, 24, 4) };
            var v = new TextBlock { Text = value, Style = (Style)FindResource("BodyTextBlockStyle"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
            Grid.SetRow(l, row); Grid.SetRow(v, row); Grid.SetColumn(v, 1);
            SysInfo.Children.Add(l); SysInfo.Children.Add(v);
            row++;
        }

        foreach (var d in await Task.Run(Care.Disks))
        {
            var facts = string.Join(" · ", new[] { d.Size, d.Wear is { } w ? L.F("знос {0}", w) : null, d.Temp, d.Hours is { } h ? L.F("увімкнений {0}", h) : null }.Where(x => x != null));
            var card = new Border { Style = (Style)FindResource("SettingCard") };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = "\uEDA2", Style = (Style)FindResource("Glyph"), Margin = new Thickness(2, 0, 18, 0) });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = d.Name, Style = (Style)FindResource("BodyTextBlockStyle") }, new TextBlock { Text = facts, Style = (Style)FindResource("Note") } } };
            Grid.SetColumn(text, 1); g.Children.Add(text);
            var state = new TextBlock { Text = d.Health, Style = (Style)FindResource("BodyStrongTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center };
            if (!d.Ok) state.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE8, 0x3B, 0x3B));
            Grid.SetColumn(state, 2); g.Children.Add(state);
            card.Child = g;
            DiskList.Children.Add(card);
        }

        foreach (var k in Care.Kinds)
        {
            var box = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 6),
                                     Content = new StackPanel { Children = { new TextBlock { Text = k.Title, Style = (Style)FindResource("BodyTextBlockStyle") }, new TextBlock { Text = k.Note, Style = (Style)FindResource("Note") } } } };
            var size = new TextBlock { Text = "…", Style = (Style)FindResource("BodyStrongTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center };
            var line = new DockPanel();
            DockPanel.SetDock(size, Dock.Right);
            line.Children.Add(size); line.Children.Add(box);
            JunkList.Children.Add(line);
            junk[k.Id] = (box, size);
        }
        await MeasureJunk();
    }

    async Task MeasureJunk()
    {
        CleanButton.IsEnabled = false;
        CleanStatus.Text = L.T("Рахую…");
        long total = 0;
        foreach (var (id, (_, size)) in junk)
        {
            long b = await Task.Run(() => Care.Size(id));
            size.Text = Care.Bytes(b);
            total += b;
        }
        CleanStatus.Text = L.F("Можна звільнити до {0}", Care.Bytes(total));
        CleanButton.IsEnabled = true;
    }

    async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var ids = junk.Where(j => j.Value.Box.IsChecked == true).Select(j => j.Key).ToList();
        if (ids.Count == 0) return;
        if (ids.Contains("bin") && MessageBox.Show(this, L.T("Кошик буде очищено назавжди. Продовжити?"), "Fuck Acer", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        CleanButton.IsEnabled = false;
        CleanStatus.Text = L.T("Очищаю…");
        long freed = 0;
        foreach (var id in ids) freed += await Task.Run(() => Care.Clean(id));
        await MeasureJunk();
        CleanStatus.Text = L.F("Звільнено {0}. Файли, які зараз відкриті, пропущено.", Care.Bytes(freed));
    }

    void MemTest_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("mdsched.exe") { UseShellExecute = true }); }
        catch (Exception ex) { Say(L.T("Перевірка пам'яті: ") + ex.Message); }
    }

    void Autostart_Click(object sender, RoutedEventArgs e) => Setup.Autostart = Autostart.IsChecked == true;

    readonly PowerCap powerCap = new();

    void Cap_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (CapBox.SelectedIndex < 0 || PowerCap.Choices[CapBox.SelectedIndex] == PowerCap.Watts) return;
        PowerCap.Watts = PowerCap.Choices[CapBox.SelectedIndex];
        powerCap.Sync();
        ShowCap();
    }

    /// <summary>Under the cap's switch: what it is doing at the moment.</summary>
    void ShowCap()
    {
        CapState.Visibility = PowerCap.Watts > 0 ? Visibility.Visible : Visibility.Collapsed;
        CapState.Text = powerCap.Mhz > 0 ? L.F("Зараз частота обмежена до {0:0.0} ГГц", powerCap.Mhz / 1000.0) : L.T("Зараз не обмежує: процесор і так у межах");
    }

    async void NoTurbo_Click(object sender, RoutedEventArgs e)
    {
        Modes.NoTurbo = NoTurbo.IsChecked == true;
        if (current is { } c) await Apply(c, quiet: false); // re-applies the mode with or without turbo
        else Say(L.T("Діятиме з наступним обраним режимом"));
    }

    void FnF_Click(object sender, RoutedEventArgs e) => FnKey.On = fnKey.Enabled = FnF.IsChecked == true;

    void AcerOff_Click(object sender, RoutedEventArgs e) => SwitchAcer(AcerOff, AcerServices.Keys);
    void AcerRestOff_Click(object sender, RoutedEventArgs e) => SwitchAcer(AcerRestOff, AcerServices.Rest);

    async void SwitchAcer(CheckBox box, AcerServices group)
    {
        bool off = box.IsChecked == true;
        box.IsEnabled = false;
        try { await Task.Run(() => group.Set(off)); Say(off ? L.T("Служби Acer вимкнено") : L.T("Служби Acer увімкнено")); }
        catch (Exception ex) { Say(L.T("Служби Acer: ") + ex.Message); }
        box.IsChecked = await Task.Run(() => group.Disabled);
        box.IsEnabled = true;
    }

    async void ChargeLimit_Click(object sender, RoutedEventArgs e)
    {
        bool on = ChargeLimit.IsChecked == true;
        ChargeLimit.IsEnabled = false;
        try { await Task.Run(() => Battery.ChargeLimit = on); Say(on ? L.T("Заряд обмежено до 80%") : L.T("Заряджання до 100%")); }
        catch (Exception ex) { Say(L.T("Ліміт заряду: ") + ex.Message); }
        ChargeLimit.IsChecked = await Task.Run(() => Battery.ChargeLimit) == true;
        ChargeLimit.IsEnabled = true;
    }

    void AutoPower_Click(object sender, RoutedEventArgs e)
    {
        Prefs.SetBool("AutoPower", AutoPower.IsChecked == true);
        ShowAutoRows();
        if (AutoPower.IsChecked == true && last is { } r) Choose(r.Online ? (Mode)AcMode.SelectedItem : (Mode)DcMode.SelectedItem); // takes effect now
    }

    void AutoModes_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loadingSettings) return;
        if (AcMode.SelectedItem is Mode ac) Prefs.SetText("AcMode", ac.Id);
        if (DcMode.SelectedItem is Mode dc) Prefs.SetText("DcMode", dc.Id);
    }

    void Rescue_Click(object sender, RoutedEventArgs e) { Prefs.SetBool("Rescue", Rescue.IsChecked == true); ShowAutoRows(); }

    void RescueLevel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!loadingSettings && RescueLevel.SelectedItem is string s) Prefs.SetInt("RescueAt", int.Parse(s.TrimEnd('%')));
    }

    async void LoadHealth()
    {
        health = await Task.Run(Battery.Health);
        if (health is not { } h) { HealthPct.Text = "—"; HealthWord.Text = L.T("не вдалося прочитати"); return; }
        HealthPct.Text = $"{h.Percent}%";
        HealthWord.Text = h.Percent >= 90 ? L.T("як нова") : h.Percent >= 80 ? L.T("добре") : h.Percent >= 65 ? L.T("помітно зношена") : L.T("сильно зношена");
        DesignWh.Text = L.F("{0:0.0} Вт·год", h.DesignWh);
        FullWh.Text = L.F("{0:0.0} Вт·год", h.FullWh);
        Cycles.Text = h.Cycles?.ToString() ?? L.T("невідомо");
        BatteryMaker.Text = L.F("{0} · {1}", h.Maker, (h.Chemistry == "LION" ? L.T("літій-іонна") : h.Chemistry));
    }

    // ---------- modes ----------

    /// <summary>Fn+F: step to the next mode, show it, apply when the presses stop.</summary>
    void NextMode()
    {
        var from = target ?? current;
        int i = from == null ? -1 : Array.IndexOf(Modes.All, from);
        target = Modes.All[(i + 1) % Modes.All.Length];
        flyout.Show(target);
        settle.Stop(); settle.Start();
    }

    async void Choose(Mode m) => await Apply(m, quiet: false);

    async Task Apply(Mode m, bool quiet)
    {
        current = m; // the cards show the choice at once; the work happens behind it
        ShowMode();
        if (busy) { queued = m; return; } // the running apply picks it up when it finishes
        busy = true;
        Say(L.T("Застосовую…"), keep: true);
        try
        {
            do
            {
                queued = null;
                await Task.Run(() => Modes.Apply(m));
                if (queued is { } next) m = next;
            } while (queued != null || m != current);
            Say(quiet ? "" : L.T("Готово"));
        }
        catch (Exception ex) { Say(L.T("Помилка: ") + ex.Message); }
        busy = false;
        ShowMode();
    }

    void ShowMode()
    {
        foreach (var o in options) o.IsChecked = (Mode)o.Tag == current;
        foreach (var item in menu.Items.OfType<MenuItem>()) if (item.Tag is Mode md) item.FontWeight = md == current ? FontWeights.SemiBold : FontWeights.Normal;
        panel?.ShowMode(current);
        if (current == null) Say(L.T("Оберіть режим"), keep: true);
        if (metrics.Count == 0) return;
        var mode = Metric("mode");
        if (current is { } c) mode.Show(c.Glyph, L.F("Режим: {0}", c.Name), glyph: true);
        else mode.Show("?", L.T("Режим не обрано"));
    }

    /// <summary>Plug/unplug rule and the low-battery rescue. Runs after every reading.</summary>
    void Automate(Reading r)
    {
        var ultra = Modes.All[0];
        if (lastOnline != r.Online)
        {
            bool first = lastOnline == null;
            lastOnline = r.Online;
            var restore = r.Online ? rescuedFrom : null;
            if (r.Online) rescuedFrom = null;
            if (Prefs.Bool("AutoPower") && (AcMode.SelectedItem, DcMode.SelectedItem) is (Mode ac, Mode dc))
            {
                var want = r.Online ? ac : dc;
                if (want != current) { Choose(want); if (!first) flyout.Show(want); }
                return;
            }
            if (restore != null && restore != current) { Choose(restore); flyout.Show(restore); }
        }
        if (Prefs.Bool("Rescue") && !r.Online && rescuedFrom == null && r.Battery <= Prefs.Int("RescueAt", 20) && current != ultra)
        {
            rescuedFrom = current ?? Modes.All[3];
            Choose(ultra);
            flyout.Show(ultra);
            tray.ShowBalloonTip(4000, L.T("Рятувальний режим"), L.F("Батарея {0}%: увімкнено Ультра-економію. Коли вставите зарядку, режим повернеться.", r.Battery), Forms.ToolTipIcon.None);
        }
    }

    // ---------- readings ----------

    readonly DispatcherTimer statusClear = new() { Interval = TimeSpan.FromSeconds(2.5) };

    /// <summary>Short status next to the page title; clears itself unless <paramref name="keep"/>.</summary>
    void Say(string text, bool keep = false)
    {
        Status.Text = text;
        statusClear.Stop();
        if (keep || text.Length == 0) return;
        statusClear.Tick -= ClearStatus; statusClear.Tick += ClearStatus;
        statusClear.Start();
    }
    void ClearStatus(object? s, EventArgs e) { statusClear.Stop(); Status.Text = ""; }

    static string Hm(TimeSpan t) => t.TotalHours >= 1 ? L.F("{0} год {1:00} хв", (int)t.TotalHours, t.Minutes) : L.F("{0} хв", Math.Max(1, t.Minutes));

    void Temp(TextBlock tb, int? t)
    {
        tb.Text = t is { } v ? $"{v}°C" : "—";
        if (t >= 85) tb.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        else if (t >= 70) tb.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        else tb.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
    }

    async void Refresh_()
    {
        if (reading) return;
        reading = true;
        Reading r;
        try
        {
            var s = await sensors;
            Model.Text = s.Model;
            r = await Task.Run(s.Read);
        }
        finally { reading = false; }
        last = r;
        history.Add(r);
        ModeStats.Add(current, r.Watts);
        Automate(r);
        ShowPages(r);
        ShowTray(r);
    }

    /// <summary>Only the page on screen is redrawn; hidden pages catch up when opened.</summary>
    void ShowPages(Reading r)
    {
        if (!IsVisible) return;
        if (HomePage.IsVisible) { ShowHome(r); ShowCap(); }
        if (ChartsPage.IsVisible) { tempChart.Show(history.Points); powerChart.Show(history.Points); chargeChart.Show(history.Points); }
        if (BatteryPage.IsVisible) ShowModeStats(r);
    }

    double? FullWhNow(Reading r) => r.FullWh ?? health?.FullWh;

    string? ModeRuntime(Mode m, Reading r) =>
        ModeStats.AvgWatts(m) is { } w && FullWhNow(r) is { } full && w > 0.5
            ? L.F("від повної батареї ≈ {0} · {1:0.0} Вт", Hm(TimeSpan.FromHours(full / w)), w) : null;

    void ShowHome(Reading r)
    {
        Temp(CpuTemp, r.CpuTemp);
        if (r.GpuTemp == 0) { GpuTemp.Text = L.T("спить"); GpuTemp.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"); } // Optimus has it off
        else Temp(GpuTemp, r.GpuTemp);
        Fans.Text = r.Fan1 is null && r.Fan2 is null ? "—" : $"{r.Fan1 ?? 0} · {r.Fan2 ?? 0}";
        Load.Text = $"{r.CpuLoad}%";

        BatteryPct.Text = $"{r.Battery}%";
        BatteryBar.Value = r.Battery;
        bool charging = r.Watts > 0, discharging = r.Watts < 0;
        // Segoe Fluent Icons battery glyphs come in tenths: EBA0..EBAA, charging EBAB..EBB5
        int tenth = Math.Clamp((int)Math.Round(r.Battery / 10.0), 0, 10);
        BatteryGlyph.Text = ((char)((charging ? 0xEBAB : 0xEBA0) + tenth)).ToString();
        BatteryState.Text = (discharging ? L.T("Від батареї") : charging ? L.T("Заряджається") : r.Online ? L.T("Від мережі") : L.T("Від батареї"))
                            + (ChargeLimit.IsChecked == true ? L.T(" · ліміт 80%") : "");

        if (r.Watts is { } w)
        {
            PowerValue.Text = L.F("{0:0.0} Вт", Math.Abs(w));
            PowerNote.Text = discharging ? L.F("середнє {0:0.0} Вт", r.AvgWatts) : L.T("іде в батарею");
        }
        else { PowerValue.Text = "—"; PowerNote.Text = r.Online ? L.T("від мережі") : " "; }
        CpuPower.Text = r.CpuWatts is { } cw ? L.F("{0:0.0} Вт", cw) : "—";

        EstimateLabel.Text = charging ? L.T("До повного заряду") : L.T("Залишок заряду");
        if (r.Estimate is { } est) { EstimateValue.Text = "≈ " + Hm(est); EstimateNote.Text = charging ? L.T("при цій швидкості") : L.T("при цьому споживанні"); }
        else { EstimateValue.Text = "—"; EstimateNote.Text = discharging ? L.T("рахую…") : r.Online && !charging ? L.T("заряджено") : " "; }

        EnergyValue.Text = r.RemainingWh is { } rem ? L.F("{0:0.0} Вт·год", rem) : "—";
        EnergyNote.Text = r.FullWh is { } full ? L.F("з {0:0.0} Вт·год", full) : " ";

        foreach (var o in options) o.Content = ModeRuntime((Mode)o.Tag, r);
    }

    void ShowModeStats(Reading r)
    {
        ModeStatsList.Children.Clear();
        foreach (var m in Modes.All)
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            var avg = ModeStats.AvgWatts(m);
            var cells = new UIElement[]
            {
                new TextBlock { Text = m.Glyph, Style = (Style)FindResource("Glyph"), FontSize = 16 },
                new TextBlock { Text = m.Name, Style = (Style)FindResource("BodyTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = avg is { } a ? L.F("{0:0.0} Вт", a) : "—", Style = (Style)FindResource("BodyTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right },
                new TextBlock { Text = avg is { } a2 && FullWhNow(r) is { } full && a2 > 0.5 ? $"≈ {Hm(TimeSpan.FromHours(full / a2))}" : L.T("ще міряю"),
                                Style = (Style)FindResource(avg == null ? "Note" : "BodyStrongTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right },
            };
            for (int i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i); row.Children.Add(cells[i]); }
            ModeStatsList.Children.Add(row);
        }
    }

    void ShowTray(Reading r)
    {
        bool charging = r.Watts > 0, discharging = r.Watts < 0;
        string leftText = r.Estimate is { } est ? (charging ? L.F("до повного ≈ {0}", Hm(est)) : $"≈ {Hm(est)}") : r.Online ? (charging ? L.T("заряджається") : L.T("від мережі")) : L.T("рахую…");
        if (panel.IsVisible) panel.ShowReading(r, leftText);

        var tip = L.F("Fuck Acer · {0}\n{1}%", current?.Name ?? L.T("режим не обрано"), r.Battery) +
                  (discharging && r.Estimate is { } e ? $" · ≈ {Hm(e)}" : "") + (r.Watts is { } tw ? L.F(" · {0:0.0} Вт", Math.Abs(tw)) : "");
        tray.Text = tip.Length > 127 ? tip[..127] : tip;
        Metric("all").Show("\uE9D9", "", glyph: true); // no tooltip: it would cover the card


        static System.Drawing.Color? Heat(int? t) => t >= 85 ? System.Drawing.Color.FromArgb(0xFF, 0x5F, 0x52) : t >= 70 ? System.Drawing.Color.FromArgb(0xFC, 0xB9, 0x00) : null;
        Metric("cpu").Show(r.CpuTemp?.ToString() ?? "–", L.F("Процесор: {0}°C", r.CpuTemp), Heat(r.CpuTemp), value: r.CpuTemp is { } ct ? $"{ct}°C" : "—");
        Metric("gpu").Show(r.GpuTemp is 0 ? "zZ" : r.GpuTemp?.ToString() ?? "–", r.GpuTemp is 0 ? L.T("Відеокарта спить") : L.F("Відеокарта: {0}°C", r.GpuTemp), Heat(r.GpuTemp),
            value: r.GpuTemp is 0 ? L.T("спить") : r.GpuTemp is { } gt ? $"{gt}°C" : "—");
        Metric("watts").Show(r.Watts is { } mw ? (Math.Abs(mw) < 10 ? $"{Math.Abs(mw):0.0}" : $"{Math.Abs(mw):0}") : "–",
            r.Watts is { } mw2 ? (mw2 < 0 ? L.F("Споживання: {0:0.0} Вт", -mw2) : L.F("Заряджання: {0:0.0} Вт", mw2)) : L.T("Споживання: від мережі не вимірюється"),
            value: r.Watts is { } mw3 ? (mw3 < 0 ? L.F("{0:0.0} Вт", -mw3) : L.F("+{0:0.0} Вт", mw3)) : L.T("від мережі"));
        Metric("left").Show(r.Estimate is { } le ? (le.TotalHours >= 10 ? $"{le.TotalHours:0}" : le.TotalHours >= 1 ? $"{le.TotalHours:0.0}" : $"{le.TotalMinutes:0}'") : "–",
            r.Estimate is { } le2 ? (charging ? L.F("До повного заряду ≈ {0}", Hm(le2)) : L.F("Залишок заряду ≈ {0}", Hm(le2))) : L.T("Залишок заряду: зараз не розраховується"),
            value: r.Estimate is { } le3 ? (charging ? L.F("до повного {0}", Hm(le3)) : Hm(le3)) : "—");
        Metric("cpuw").Show(r.CpuWatts is { } c2 ? (c2 < 10 ? $"{c2:0.0}" : $"{c2:0}") : "–", r.CpuWatts is { } c3 ? L.F("Процесор споживає {0:0.0} Вт", c3) : L.T("Потужність процесора недоступна"),
            value: r.CpuWatts is { } c4 ? L.F("{0:0.0} Вт", c4) : "—");
        // thousands of rpm: "3200" doesn't fit 16 px, "3.2" does
        static string Krpm(int? rpm) => rpm switch { null => "–", 0 => "0", < 10000 => $"{rpm / 1000.0:0.0}", _ => $"{rpm / 1000}" };
        Metric("fan1").Show(Krpm(r.Fan1), r.Fan1 is { } f1 ? (f1 == 0 ? L.T("Кулер процесора стоїть") : L.F("Кулер процесора: {0} об/хв", f1)) : L.T("Кулер процесора: немає даних"),
            value: r.Fan1 is { } f3 ? (f3 == 0 ? L.T("стоїть") : L.F("{0} об/хв", f3)) : "—");
        Metric("fan2").Show(Krpm(r.Fan2), r.Fan2 is { } f2 ? (f2 == 0 ? L.T("Кулер відеокарти стоїть") : L.F("Кулер відеокарти: {0} об/хв", f2)) : L.T("Кулер відеокарти: немає даних"),
            value: r.Fan2 is { } f4 ? (f4 == 0 ? L.T("стоїть") : L.F("{0} об/хв", f4)) : "—");
        if (r.Battery >= 100) Metric("battery").Show("", L.T("Батарея: 100%"), glyph: true, value: "100%"); // "100" doesn't fit 16 px
        else Metric("battery").Show($"{r.Battery}", L.F("Батарея: {0}%", r.Battery), value: $"{r.Battery}%" + (charging ? L.T(", заряджається") : ""));
        if (card.IsVisible) card.Fill(CardTitle, metrics);
    }
}
