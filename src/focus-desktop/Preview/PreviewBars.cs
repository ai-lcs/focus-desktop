#if A2_PREVIEW
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Cursors = System.Windows.Input.Cursors;
using Color = System.Windows.Media.Color;
using static focus_desktop.PreviewWindow;

namespace focus_desktop;

internal sealed class PreviewBars
{
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(244, 250, 255));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(178, 203, 218));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(99, 243, 212));
    private static readonly Brush Selected = new SolidColorBrush(Color.FromArgb(24, 77, 251, 223));
    private static readonly Brush Line = new SolidColorBrush(Color.FromArgb(39, 198, 248, 255));
    private static readonly Brush Hover = new SolidColorBrush(Color.FromArgb(18, 222, 255, 255));
    private readonly Action<string, string> _send;
    private readonly StackPanel _tabs = Row();
    private readonly TextBlock _clock = Label("", 14);
    private readonly TextBlock _timer = Label("", 13);
    private readonly Button _mini;
    private readonly Button _settings;
    private readonly Dictionary<string, Button> _apps = new();
    private (string Tabs, string Active, string External) _last;

    public Grid Header { get; } = new() { Background = Brushes.Transparent };
    public Grid Sidebar { get; } = new();

    public PreviewBars(Action<string, string> send)
    {
        _send = send;
        Header.SetValue(TextElement.ForegroundProperty, Ink);
        Sidebar.SetValue(TextElement.ForegroundProperty, Ink);
        Header.Children.Add(new Border { Background = Line, Height = 1, VerticalAlignment = VerticalAlignment.Bottom });
        var bar = new DockPanel { Margin = new Thickness(12, 0, 12, 1) };
        Header.Children.Add(bar);
        Header.MouseLeftButtonDown += (_, e) =>
        {
            if (Window.GetWindow(Header) is not { } window) return;
            if (e.ClickCount == 2)
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };

        bar.Children.Add(ActionButton(Icon("panel", 19), "切换软件栏", "rail"));
        var brand = Label("Focus ", 17);
        brand.FontWeight = FontWeights.Bold;
        brand.Inlines.Add(new Run("Desk") { Foreground = Accent });
        brand.Margin = new Thickness(10, 0, 0, 0);
        bar.Children.Add(ActionButton(Row(Icon("brand", 27), brand), "返回首页", "tab", "home", 7));
        bar.Children.Add(Divider());

        _settings = ActionButton(Icon("settings", 19), "桌面设置", "settings");
        _timer.Foreground = Accent;
        _mini = ActionButton(_timer, "返回计时器", "tab", "home");
        var battery = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M2 7H19V17H2ZM22 11V13M5 10H15V14H5ZM5 12H15"),
            Stroke = Ink, StrokeThickness = 1.75, Width = 24, Height = 24,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = "剩余电量（示例）"
        };
        var exitLabel = Label("退出", 13);
        exitLabel.Margin = new Thickness(6, 0, 0, 0);
        var system = Row(_mini, _settings, ActionButton(Icon("volume", 19), "音量", "volume"),
            ActionButton(Icon("sun", 19), "亮度", "sun"), battery, Label("86%", 13), Divider(),
            ActionButton(Row(Icon("exit", 16), exitLabel), "退出", "exit"));
        foreach (FrameworkElement item in system.Children) item.Margin = new Thickness(2, 0, 2, 0);
        battery.Margin = new Thickness(10, 0, 3, 0);
        DockPanel.SetDock(system, Dock.Right);
        bar.Children.Add(system);

        var strip = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var add = ActionButton(Icon("plus", 19), "新建标签页", "add");
        DockPanel.SetDock(add, Dock.Right);
        strip.Children.Add(add);
        var scroll = new ScrollViewer { Content = _tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalContentAlignment = VerticalAlignment.Center };
        scroll.Resources[SystemParameters.HorizontalScrollBarHeightKey] = 5d;
        scroll.Resources[SystemParameters.HorizontalScrollBarButtonWidthKey] = 0d;
        scroll.PreviewMouseWheel += (_, e) =>
        {
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        strip.Children.Add(scroll);
        bar.Children.Add(strip);

        Sidebar.Children.Add(new Border { Background = Line, Width = 1, HorizontalAlignment = HorizontalAlignment.Right });
        var rail = new DockPanel { Margin = new Thickness(8, 17, 9, 12) };
        Sidebar.Children.Add(rail);
        var prefs = RailButton("settings", "设置", "settings");
        DockPanel.SetDock(prefs, Dock.Bottom);
        rail.Children.Add(prefs);
        var apps = new StackPanel();
        _clock.FontWeight = FontWeights.SemiBold;
        _clock.Margin = new Thickness(0, 2, 0, 20);
        apps.Children.Add(_clock);
        _apps[""] = RailButton("home", "桌面", "back");
        apps.Children.Add(_apps[""]);
        apps.Children.Add(new Border { Background = Line, Width = 35, Height = 1, Margin = new Thickness(0, 13, 0, 15) });
        foreach (var (key, name) in new[] { ("vscode", "VS Code"), ("codex", "Codex"), ("word", "Word") })
        {
            var app = RailButton(key, name, "app", key);
            app.Margin = new Thickness(0, 0, 0, 5);
            apps.Children.Add(_apps[key] = app);
        }
        rail.Children.Add(new ScrollViewer { Content = apps, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
    }

    public void Update(JsonElement state)
    {
        _clock.Text = state.GetProperty("time").GetString();
        _timer.Text = state.GetProperty("mini").GetString();
        _mini.Visibility = string.IsNullOrEmpty(_timer.Text) ? Visibility.Collapsed : Visibility.Visible;
        var rail = state.GetProperty("rail").GetBoolean();
        Sidebar.Visibility = rail ? Visibility.Visible : Visibility.Collapsed;
        _settings.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        var tabs = state.GetProperty("tabs");
        var active = state.GetProperty("active").GetString()!;
        var external = state.GetProperty("external").GetString()!;
        var next = (tabs.GetRawText(), active, external);
        if (_last == next) return;
        _last = next;
        foreach (var (key, button) in _apps)
        {
            button.Background = key == external ? Selected : Brushes.Transparent;
            button.Foreground = key == external ? Accent : Ink;
        }
        _tabs.Children.Clear();
        AddTab("home", "首页", "home", false);
        AddTab("files", "学习文件", "folder", false);
        foreach (var tab in tabs.EnumerateArray())
            AddTab(tab.GetProperty("id").GetString()!, tab.GetProperty("name").GetString()!, tab.GetProperty("key").GetString()!, true);

        void AddTab(string id, string name, string key, bool close)
        {
            bool current = active == id && external.Length == 0;
            var title = Label(name, 13);
            title.MaxWidth = 120;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
            title.Margin = new Thickness(6, 0, 0, 0);
            var open = ActionButton(Row(Glyph(key, 16), title), name, "tab", id, 6);
            open.Foreground = current ? Accent : Dim;
            var row = Row(open);
            if (close)
            {
                var remove = ActionButton(Icon("x", 14), "关闭 " + name, "close", id, 4);
                remove.Height = 22;
                row.Children.Add(remove);
            }
            var tab = new Border { Child = row, Height = 37, CornerRadius = new CornerRadius(10),
                Background = current ? Selected : Brushes.Transparent, Margin = new Thickness(0, 0, 2, 0) };
            _tabs.Children.Add(tab);
            if (current) tab.Loaded += (_, _) => tab.BringIntoView();
        }
    }

    private Button RailButton(string icon, string label, string action, string value = "")
    {
        var text = Label(label, 11.5);
        text.Margin = new Thickness(0, 7, 0, 0);
        var button = ActionButton(new StackPanel { Children = { Glyph(icon, 25), text } }, label, action, value);
        button.Height = 71;
        return button;
    }

    private Button ActionButton(FrameworkElement content, string title, string action, string value = "", double padding = 7)
    {
        var button = new Button { Style = (Style)Application.Current.FindResource("NavBtn"),
            Content = content, ToolTip = title, Cursor = Cursors.Hand, Height = 34, MinWidth = action == "close" ? 22 : 34,
            BorderThickness = new Thickness(0), Padding = new Thickness(padding, 0, padding, 0),
            Foreground = Ink, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => _send(action, value);
        button.MouseEnter += (_, _) => { if (button.Background == Brushes.Transparent) button.Background = Hover; };
        button.MouseLeave += (_, _) => { if (button.Background == Hover) button.Background = Brushes.Transparent; };
        return button;
    }

    private static FrameworkElement Glyph(string key, double size)
    {
        var image = Icon(key, size);
        if (key is not ("home" or "folder")) return image;
        var mask = new Border { Width = size, Height = size, OpacityMask = new ImageBrush(image.Source) };
        mask.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Foreground")
            { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return mask;
    }

    private static Border Divider() => new() { Background = Line, Height = 21, Width = 1, Margin = new Thickness(8, 0, 9, 0) };
    private static TextBlock Label(string text, double size) => new() { Text = text, FontSize = size,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private static StackPanel Row(params FrameworkElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }
}
#endif
