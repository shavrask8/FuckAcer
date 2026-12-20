using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace FuckAcer;

/// <summary>Hover over the main tray icon: a small Windows 11 flyout with every reading, each with its colour mark.
/// Never takes focus; goes away when the pointer leaves the icon and the card.</summary>
sealed class HoverCard : Window
{
    readonly TextBlock header = new() { Text = "Fuck Acer" };
    readonly Grid rows = new() { Margin = new Thickness(0, 10, 0, 0) };
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly DispatcherTimer delay = new() { Interval = TimeSpan.FromMilliseconds(300) };
    System.Drawing.Point anchor; // where the pointer was over the tray icon, in screen pixels
    public event Action? Opened, Dismissed;

    public HoverCard()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Typography.SetNumeralAlignment(this, FontNumeralAlignment.Tabular);
        header.Style = (Style)Application.Current.FindResource("BodyStrongTextBlockStyle");
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 90 });

        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.3, Direction = 270 },
            Child = new StackPanel { Children = { header, rows } },
        };
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "SurfaceStrokeColorFlyoutBrush");
        Content = card;

        delay.Tick += (_, _) => { delay.Stop(); Open(); };
        watch.Tick += (_, _) =>
        {
            var p = Forms.Cursor.Position;
            // the icon sends no events while the pointer rests on it, so "left" means: moved away from it and not onto the card
            bool nearIcon = Math.Abs(p.X - anchor.X) <= 14 && Math.Abs(p.Y - anchor.Y) <= 14;
            if (!nearIcon && !IsMouseOver) Close_();
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000080); // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
        };
    }

    /// <summary>Called on every mouse move over the tray icon.</summary>
    public void Hover()
    {
        anchor = Forms.Cursor.Position;
        if (!IsVisible && !delay.IsEnabled) delay.Start();
        watch.Start();
    }

    public void Close_() { delay.Stop(); watch.Stop(); if (IsVisible) { Hide(); Dismissed?.Invoke(); } }

    void Open()
    {
        Opened?.Invoke(); // fresh numbers first
        Show();
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var area = SystemParameters.WorkArea;
        double x = anchor.X / dpi.DpiScaleX - ActualWidth / 2;
        Left = Math.Clamp(x, area.Left, area.Right - ActualWidth);
        Top = area.Bottom - ActualHeight + 8;
    }

    /// <summary>A Windows 11 icon for each reading, in the reading's colour; the fan has no Segoe glyph, so it's drawn.</summary>
    static FrameworkElement RowIcon(TrayMetric m, Brush brush)
    {
        string? glyph = m.Id switch
        {
            "cpu" or "gpu" => "\uE9CA",   // thermometer
            "watts" => "\uE945",          // lightning
            "cpuw" => "\uE950",           // chip
            "left" => "\uE916",           // stopwatch
            "battery" => ((char)(0xE850 + Math.Clamp((int.TryParse(m.Value.Split('%')[0], out var b) ? b : 0) / 10, 0, 10))).ToString(),
            _ => null,
        };
        var box = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        if (glyph != null)
            box.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 16, Foreground = brush,
                                             HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        else box.Children.Add(new System.Windows.Shapes.Path { Data = Fan, Fill = brush, Stretch = Stretch.Uniform, Margin = new Thickness(1) });
        return box;
    }

    static readonly Geometry Fan = MakeFan();
    static Geometry MakeFan()
    {
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (int i = 0; i < 3; i++)
        {
            var blade = Geometry.Parse("M8,8 C7.2,5 8,1.2 10.6,1 C13.4,0.8 13.6,4.6 9.6,7.4 Z").Clone();
            blade.Transform = new RotateTransform(i * 120, 8, 8);
            g.Children.Add(blade);
        }
        g.Children.Add(new EllipseGeometry(new Point(8, 8), 1.8, 1.8));
        g.Freeze();
        return g;
    }

    public void Fill(string title, IEnumerable<TrayMetric> metrics)
    {
        header.Text = title;
        rows.Children.Clear();
        rows.RowDefinitions.Clear();
        int r = 0;
        foreach (var m in metrics)
        {
            if (m.MarkOn(!Chart.DarkTheme) is not { } c) continue;
            rows.RowDefinitions.Add(new RowDefinition());
            var bar = RowIcon(m, new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)));
            var name = new TextBlock { Text = m.Title.Split(',', '、', '，')[0], Style = (Style)Application.Current.FindResource("Note"), Margin = new Thickness(0, 3, 24, 3) };
            var value = new TextBlock { Text = m.Value, Style = (Style)Application.Current.FindResource("BodyStrongTextBlockStyle"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            foreach (var (e, col) in new (UIElement, int)[] { (bar, 0), (name, 1), (value, 2) }) { Grid.SetRow(e, r); Grid.SetColumn(e, col); rows.Children.Add(e); }
            r++;
        }
    }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
}
