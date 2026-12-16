#if INTEGRATION
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace focus_desktop;

internal static class TidePopup
{
    private const double Width = 290;
    internal static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(178, 203, 218));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(99, 243, 212));
    private static readonly Brush Hover = new SolidColorBrush(Color.FromArgb(26, 99, 243, 212));

    internal static Popup Create(FrameworkElement content) => new()
    {
        StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom,
        VerticalOffset = 8,
        Child = new Border
        {
            Width = Width, CornerRadius = new CornerRadius(18),
            Background = new LinearGradientBrush(Color.FromRgb(19, 44, 62), Color.FromRgb(11, 23, 44), 65),
            BorderBrush = new SolidColorBrush(Color.FromRgb(57, 83, 104)),
            BorderThickness = new Thickness(1), Child = content
        }
    };

    internal static void Show(Popup popup, Button anchor)
    {
        popup.PlacementTarget = anchor;
        popup.HorizontalOffset = anchor.ActualWidth - Width;
        popup.IsOpen = true;
    }

    internal static DockPanel Header(TextBlock title, TextBlock status)
    {
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.Foreground = Brushes.White;
        title.FontWeight = FontWeights.SemiBold;
        title.FontSize = status.FontSize = 14;
        status.Foreground = Accent;
        DockPanel.SetDock(status, Dock.Right);
        return new DockPanel { Margin = new Thickness(4, 1, 4, 10), Children = { status, title } };
    }

    internal static Button SiteButton(Border icon, string name, string action, bool enabled)
    {
        var hint = new TextBlock { Text = action, FontSize = 12, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(hint, Dock.Right);
        var title = new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new DockPanel { Width = 222, Children = { icon, hint, title } };
        var button = new Button { Style = (Style)Application.Current.FindResource("NavBtn"),
            Content = row, Height = 42, Padding = new Thickness(0), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), IsEnabled = enabled, Opacity = enabled ? 1 : 0.5, ToolTip = name };
        void Highlight()
        {
            bool active = button.IsMouseOver || button.IsKeyboardFocused;
            button.Background = active ? Hover : Brushes.Transparent;
            hint.Foreground = active ? Accent : Dim;
        }
        button.MouseEnter += (_, _) => Highlight();
        button.MouseLeave += (_, _) => Highlight();
        button.IsKeyboardFocusedChanged += (_, _) => Highlight();
        return button;
    }
}
#endif
