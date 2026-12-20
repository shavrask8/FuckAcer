using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace FuckAcer;

/// <summary>Windows 11 style OSD above the taskbar (like the volume flyout): mode glyph + name, fades out.</summary>
sealed class ModeFlyout : Window
{
    readonly TextBlock glyph, name;
    readonly DispatcherTimer hide = new() { Interval = TimeSpan.FromSeconds(1.6) };

    public ModeFlyout()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;

        glyph = new TextBlock { Style = (Style)Application.Current.FindResource("Glyph"), FontSize = 22, Margin = new Thickness(0, 0, 14, 0) };
        name = new TextBlock { Style = (Style)Application.Current.FindResource("BodyStrongTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, name } };
        var card = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20, 14, 24, 14),
            Margin = new Thickness(16), // room for the shadow
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.35, Direction = 270 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "SurfaceStrokeColorFlyoutBrush");
        Content = card;
        hide.Tick += (_, _) => { hide.Stop(); BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250))); };
    }

    public void Show(Mode m)
    {
        glyph.Text = m.Glyph;
        name.Text = m.Name;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible) Show();
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Bottom - ActualHeight - 24;
        hide.Stop(); hide.Start();
    }
}
