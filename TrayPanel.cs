using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace FuckAcer;

/// <summary>Left click on the tray icon: a small Quick-Settings-like panel above the taskbar —
/// mode tiles, battery, the main numbers, and a way into the full window. Closes when it loses focus.</summary>
sealed class TrayPanel : Window
{
    readonly List<RadioButton> tiles = [];
    DateTime hiddenAt;
    readonly TextBlock battery = Big(), left = Note(" "), cpu = Value(), gpu = Value(), watts = Value(), cpuWatts = Value();

    public TrayPanel(Action<Mode> choose, Action open)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 392;
        SizeToContent = SizeToContent.Height;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Typography.SetNumeralAlignment(this, FontNumeralAlignment.Tabular);
        Deactivated += (_, _) => { Hide(); hiddenAt = DateTime.UtcNow; };

        var modes = new UniformGrid { Columns = Modes.All.Length, Margin = new Thickness(-2, 14, -2, 0) };
        foreach (var m in Modes.All)
        {
            var t = new RadioButton { Style = (Style)Application.Current.FindResource("ModeTile"), DataContext = m, GroupName = "panel", Tag = m };
            System.Windows.Automation.AutomationProperties.SetName(t, m.Name);
            t.ToolTip = m.Name;
            t.Click += (_, _) => choose(m);
            tiles.Add(t);
            modes.Children.Add(t);
        }

        var numbers = new UniformGrid { Columns = 4, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var (caption, value) in new[] { (L.T("Процесор"), cpu), (L.T("Відеокарта"), gpu), (L.T("Від батареї"), watts), (L.T("Процесор, Вт"), cpuWatts) })
            numbers.Children.Add(new StackPanel { Children = { Note(caption), value } });

        var openButton = new Button { Content = L.T("Відкрити Fuck Acer"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        openButton.Click += (_, _) => { Hide(); open(); };

        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20, 18, 20, 16),
            Margin = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Opacity = 0.35, Direction = 270 },
            Child = new StackPanel
            {
                Children =
                {
                    new DockPanel { Children = { battery, left } },
                    modes,
                    numbers,
                    openButton,
                }
            }
        };
        DockPanel.SetDock(battery, Dock.Left);
        left.VerticalAlignment = VerticalAlignment.Bottom;
        left.Margin = new Thickness(12, 0, 0, 5);
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "SurfaceStrokeColorFlyoutBrush");
        Content = card;
    }

    static TextBlock Big() => new() { Style = (Style)Application.Current.FindResource("SubtitleTextBlockStyle"), Text = "—" };
    static TextBlock Value() => new() { Style = (Style)Application.Current.FindResource("BodyStrongTextBlockStyle"), Text = "—" };
    static TextBlock Note(string text) => new() { Style = (Style)Application.Current.FindResource("Note"), Text = text };

    public void ShowMode(Mode? current) { foreach (var t in tiles) t.IsChecked = (Mode)t.Tag == current; }

    public void ShowReading(Reading r, string leftText)
    {
        battery.Text = $"{r.Battery}%";
        left.Text = leftText;
        cpu.Text = r.CpuTemp is { } c ? $"{c}°C" : "—";
        gpu.Text = r.GpuTemp is 0 ? L.T("спить") : r.GpuTemp is { } g ? $"{g}°C" : "—";
        watts.Text = r.Watts is < 0 ? L.F("{0:0.0} Вт", -r.Watts) : "—";
        cpuWatts.Text = r.CpuWatts is { } w ? L.F("{0:0.0} Вт", w) : "—";
    }

    /// <summary>Opens above the taskbar's corner, like the system flyouts.</summary>
    public void Toggle()
    {
        if (IsVisible) { Hide(); return; }
        // the click on the tray icon is what took focus away and hid it: that click means "close"
        if ((DateTime.UtcNow - hiddenAt).TotalMilliseconds < 400) return;
        Show();
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth + 4;
        Top = area.Bottom - ActualHeight + 4;
        Activate();
    }
}
