#if A2_PREVIEW || INTEGRATION
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Cursors = System.Windows.Input.Cursors;
using Color = System.Windows.Media.Color;
#if INTEGRATION
using focus_desktop.Services;
using static focus_desktop.MainWindow;
#else
using static focus_desktop.PreviewWindow;
#endif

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
    private readonly StackPanel _fixed = Row();
    private readonly UniformGrid _tabs = new() { Rows = 1, Columns = 5 };
    private readonly StackPanel _appList = new();
    private readonly Button _add;
    private readonly TextBlock _brand;
    private readonly TextBlock _exitLabel;
#if FULL_DESKTOP
    internal Action<bool, int, int>? Reorder;
    internal Action? OutsideSettings;
    private readonly Button _exit;
    internal bool ExitReady => _exit.IsVisible && _exit.IsEnabled && _exit.IsHitTestVisible
        && _exit.ActualWidth > 0 && _exit.ActualHeight > 0;
#endif
    private string? _appState;
    private readonly TextBlock _clock = Label("", 14);
    private readonly TextBlock _timer = Label("", 13);
    private readonly Button _mini;
    private readonly Dictionary<string, Button> _apps = new();
    private readonly List<Action<string>> _selectTab = new();
    private (string Tabs, string Active, string External) _last;

    public Grid Header { get; } = new() { Background = Brushes.Transparent };
    public Grid Sidebar { get; } = new();

#if INTEGRATION
    public Button AddButton => _add;
    private readonly Dictionary<string, NavigationIcons> _appIcons = new();
    private readonly Dictionary<string, NavigationIcons> _siteIcons = new();

    internal System.IO.Stream? OpenAppIcon(string id) => _appIcons.GetValueOrDefault(id)?.OpenPng();

    public void SetAppIcons(IReadOnlyList<ExternalAppEntry> entries)
    {
        var keep = entries.Select(entry => entry.Id).ToHashSet();
        foreach (var id in _appIcons.Keys.Where(id => !keep.Contains(id)).ToArray())
            _appIcons.Remove(id);
        foreach (var entry in entries)
        {
            if (_appIcons.ContainsKey(entry.Id)) continue;
            _appIcons[entry.Id] = new NavigationIcons(entry.Id, entry);
            _appState = null;
        }
    }

    public void LoadSiteIcon(string tabId, string siteUrl)
    {
        if (_siteIcons.TryGetValue(tabId, out var previous) && previous.Matches(siteUrl)) return;
        ForgetSiteIcon(tabId);
        if (!Uri.TryCreate(siteUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return;
        _siteIcons[tabId] = new NavigationIcons(uri.GetLeftPart(UriPartial.Authority));
        _last = default;
    }

    public void TrackSiteIcon(string tabId, string siteUrl, Microsoft.Web.WebView2.WinForms.WebView2 view)
    {
        LoadSiteIcon(tabId, siteUrl);
        if (_siteIcons.TryGetValue(tabId, out var icon) && view.CoreWebView2 is { } core)
            icon.Track(core);
    }

    public void ForgetSiteIcon(string tabId)
    {
        if (_siteIcons.Remove(tabId, out var icon)) icon.Detach();
    }

    public void DisposeIcons()
    {
        foreach (var icon in _siteIcons.Values) icon.Detach();
        _siteIcons.Clear();
        _appIcons.Clear();
    }

    public void UpdateClock(string time, string mini)
    {
        if (_clock.Text != time) _clock.Text = time;
        if (_timer.Text != mini) _timer.Text = mini;
        _mini.Visibility = mini.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public PreviewBars(Action<string, string> send, FrameworkElement controls, FrameworkElement battery, FrameworkElement softwareNotice)
#else
    public PreviewBars(Action<string, string> send)
#endif
    {
        _send = send;
        Header.SetValue(TextElement.ForegroundProperty, Ink);
        Sidebar.SetValue(TextElement.ForegroundProperty, Ink);
        Header.Children.Add(new Border { Background = Line, Height = 1, VerticalAlignment = VerticalAlignment.Bottom });
        var bar = new DockPanel { Margin = new Thickness(12, 0, 12, 1) };
        Header.Children.Add(bar);
#if !FULL_DESKTOP
        Header.MouseLeftButtonDown += (_, e) =>
        {
            if (Window.GetWindow(Header) is not { } window) return;
            if (e.ClickCount == 2)
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };

#endif
        var brand = _brand = Label("Focus ", 17);
        brand.FontWeight = FontWeights.Bold;
        brand.Inlines.Add(new Run("Desk") { Foreground = Accent });
        brand.Margin = new Thickness(8, 0, 0, 0);
        bar.Children.Add(ActionButton(Row(Icon("brand", 27), brand), "返回首页", "tab", "home", 7));
        bar.Children.Add(Divider());

        _timer.Foreground = Accent;
        _mini = ActionButton(_timer, "返回计时器", "tab", "home");
#if !INTEGRATION
        var battery = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M2 7H19V17H2ZM22 11V13M5 10H15V14H5ZM5 12H15"),
            Stroke = Ink, StrokeThickness = 1.75, Width = 24, Height = 24,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = "剩余电量（示例）"
        };
#endif
        var exitLabel = _exitLabel = Label("退出", 13);
        exitLabel.Margin = new Thickness(6, 0, 0, 0);
#if INTEGRATION
        battery.ToolTip = "电脑电源与剩余电量";
        var system = Row(_mini, controls, battery, Divider(),
#else
        var system = Row(_mini, ActionButton(Icon("volume", 19), "音量", "volume"),
            ActionButton(Icon("sun", 19), "亮度", "sun"), battery, Label("86%", 13), Divider(),
#endif
#if FULL_DESKTOP
            _exit =
#endif
            ActionButton(Row(Icon("exit", 16), exitLabel), "退出", "exit"));
        foreach (FrameworkElement item in system.Children) item.Margin = new Thickness(1, 0, 1, 0);
        battery.Margin = new Thickness(10, 0, 3, 0);
        DockPanel.SetDock(system, Dock.Right);
        bar.Children.Add(system);

        _add = ActionButton(Icon("plus", 19), "新建标签页", "add");
        DockPanel.SetDock(_add, Dock.Right);
        bar.Children.Add(_add);
        bar.Children.Add(_fixed);
        bar.Children.Add(_tabs);
        Header.SizeChanged += (_, _) => FitHeader();
        _mini.IsVisibleChanged += (_, _) => FitHeader();
        _tabs.SizeChanged += (_, _) => FitTitles();

        Sidebar.Children.Add(new Border { Background = Line, Width = 1, HorizontalAlignment = HorizontalAlignment.Right });
        var rail = new DockPanel { Margin = new Thickness(8, 17, 9, 12) };
        Sidebar.Children.Add(rail);
        var prefs = RailButton(Icon("settings", 25), "设置", "settings");
#if FULL_DESKTOP
        Header.PreviewMouseDown += (_, _) => OutsideSettings?.Invoke();
        Sidebar.PreviewMouseDown += (_, _) => { if (!prefs.IsMouseOver) OutsideSettings?.Invoke(); };
#endif
        DockPanel.SetDock(prefs, Dock.Bottom);
        rail.Children.Add(prefs);
#if INTEGRATION
        // Keep transient status off the grid hosting the native browser windows.
        DockPanel.SetDock(softwareNotice, Dock.Bottom);
        rail.Children.Add(softwareNotice);
#endif
        var pinned = new StackPanel();
        DockPanel.SetDock(pinned, Dock.Top);
        rail.Children.Add(pinned);
        _clock.FontWeight = FontWeights.SemiBold;
        _clock.Margin = new Thickness(0, 2, 0, 0);
        pinned.Children.Add(_clock);
        pinned.Children.Add(new Border { Background = Line, Width = 35, Height = 1, Margin = new Thickness(0, 13, 0, 15) });
        rail.Children.Add(new ScrollViewer { Content = _appList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
    }

    public void Update(JsonElement state)
    {
#if !INTEGRATION
        _clock.Text = state.GetProperty("time").GetString();
        _timer.Text = state.GetProperty("mini").GetString();
        _mini.Visibility = string.IsNullOrEmpty(_timer.Text) ? Visibility.Collapsed : Visibility.Visible;
#endif
        var apps = state.GetProperty("apps");
        var appsChanged = _appState != apps.GetRawText();
        if (appsChanged)
        {
            _appState = apps.GetRawText();
            _appList.Children.Clear();
            _apps.Clear();
            foreach (var entry in apps.EnumerateArray())
            {
                var id = entry.GetProperty("id").GetString()!;
                var name = entry.GetProperty("name").GetString()!;
                var badge = Badge(entry, 28);
                var app = RailButton(badge, name, "app", id);
#if INTEGRATION
                AutomationProperties.SetAutomationId(app, "app_" + id);
                if (_appIcons.TryGetValue(id, out var slot)) slot.Attach(app, badge);
#endif
                app.Margin = new Thickness(0, 0, 0, 5);
                _appList.Children.Add(_apps[id] = app);
#if FULL_DESKTOP
                EnableDrag(app, app, _appList);
#endif
            }
        }
        var tabs = state.GetProperty("tabs");
        var active = state.GetProperty("active").GetString()!;
        var external = state.GetProperty("external").GetString()!;
        var next = (Tabs: tabs.GetRawText(), active, external);
        if (!appsChanged && _last == next) return;
        var rebuildTabs = _last.Tabs != next.Tabs;
        _last = next;
        foreach (var (key, button) in _apps)
        {
            button.Background = key == external ? Selected : Brushes.Transparent;
            button.Foreground = key == external ? Accent : Ink;
        }
        var selectedTab = external.Length == 0 ? active : "";
        if (!rebuildTabs)
        {
            foreach (var select in _selectTab) select(selectedTab);
            return;
        }
        _selectTab.Clear();
        _fixed.Children.Clear();
        _tabs.Children.Clear();
        AddTab("home", "首页", Glyph("home", 16), false);
        AddTab("files", "学习文件", Glyph("folder", 16), false);
        foreach (var tab in tabs.EnumerateArray().Take(_tabs.Columns))
            AddTab(tab.GetProperty("id").GetString()!, tab.GetProperty("name").GetString()!, Badge(tab, 16), true);

        bool full = _tabs.Children.Count == _tabs.Columns;
        _add.Opacity = full ? 0.8 : 1;
        _add.ToolTip = full ? "已打开 5 个网页，可切换站点" : "新建标签页";
        FitHeader();
        FitTitles();

        void AddTab(string id, string name, FrameworkElement icon, bool web)
        {
#if INTEGRATION
            var title = Label(name, web ? 11.5 : 13);
#else
            var title = Label(name, web ? 12 : 13);
#endif
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.Margin = new Thickness(web ? 5 : 6, 0, 0, 0);
            var content = new DockPanel { Children = { icon, title } };
            var open = ActionButton(content, name, "tab", id, web ? 1 : 6);
#if INTEGRATION
            AutomationProperties.SetAutomationId(open, "tab_" + id);
            if (web && _siteIcons.TryGetValue(id, out var slot)) slot.Attach(open, (Border)icon);
#endif
            open.MinWidth = web ? 0 : 34;
            var row = new DockPanel();
            if (web)
            {
                var remove = ActionButton(Icon("x", 14), "关闭 " + name, "close", id, 4);
                remove.Height = 22;
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
            }
            row.Children.Add(open);
            var tab = new Border
            {
                Child = row, Tag = title, Height = 35, CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(web ? 1 : 0),
                Padding = new Thickness(web ? 3 : 0, 0, web ? 1 : 0, 0),
                Margin = new Thickness(1.5, 0, 1.5, 0)
            };
            var background = web ? new SolidColorBrush(Color.FromArgb(9, 182, 230, 255)) : Brushes.Transparent;
            void Select(string selected)
            {
                var current = selected == id;
                if (tab.Background != null && current == (tab.Background == Selected)) return;
                title.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
                open.Foreground = current ? Accent : Dim;
                tab.BorderBrush = current ? new SolidColorBrush(Color.FromArgb(122, 99, 243, 212)) : Line;
                tab.Background = current ? Selected : background;
            }
            _selectTab.Add(Select);
            Select(selectedTab);
#if FULL_DESKTOP
            if (web) EnableDrag(open, tab, _tabs);
#endif
            if (web) _tabs.Children.Add(tab);
            else _fixed.Children.Add(tab);
        }
    }

#if FULL_DESKTOP
    private void EnableDrag(Button handle, FrameworkElement item, System.Windows.Controls.Panel strip)
    {
        bool web = strip == _tabs;
        var scroll = strip.Parent as ScrollViewer;
        double start = 0;
        int from = -1, to = -1;
        System.Windows.Threading.DispatcherTimer? edge = null;
        double Position() => web ? Mouse.GetPosition(strip).X : Mouse.GetPosition(strip).Y;

        void Preview()
        {
            var step = web ? strip.ActualWidth / _tabs.Columns : item.ActualHeight + item.Margin.Bottom;
            if (step <= 0) return;
            var offset = Math.Clamp(Position() - start, -from * step, (strip.Children.Count - 1 - from) * step);
            var previous = to;
            to = from + (int)Math.Round(offset / step);
            for (int i = 0; i < strip.Children.Count; i++)
            {
                if (i != from && (i < Math.Min(previous, to) || i > Math.Max(previous, to) || previous == to)) continue;
                var child = strip.Children[i];
                if (child.RenderTransform is not TranslateTransform move)
                    child.RenderTransform = move = new TranslateTransform();
                var axis = web ? TranslateTransform.XProperty : TranslateTransform.YProperty;
                if (i == from) move.SetValue(axis, offset);
                else
                {
                    var shift = i > from && i <= to ? -step : i < from && i >= to ? step : 0;
                    move.BeginAnimation(axis, new System.Windows.Media.Animation.DoubleAnimation(
                        shift, TimeSpan.FromMilliseconds(100)) { DecelerationRatio = 1 });
                }
            }
        }

        handle.PreviewMouseLeftButtonDown += (_, _) => start = Position();
        handle.PreviewMouseMove += (_, e) =>
        {
            if (!handle.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed || strip.Children.Count < 2) return;
            if (from < 0)
            {
                var threshold = web ? SystemParameters.MinimumHorizontalDragDistance : SystemParameters.MinimumVerticalDragDistance;
                if (Math.Abs(Position() - start) < threshold) return;
                to = from = strip.Children.IndexOf(item);
                System.Windows.Controls.Panel.SetZIndex(item, 1);
                item.Opacity = 0.85;
                handle.Cursor = web ? Cursors.SizeWE : Cursors.SizeNS;
                if (scroll != null && scroll.ScrollableHeight > 0)
                {
                    edge = new() { Interval = TimeSpan.FromMilliseconds(24) };
                    edge.Tick += (_, _) =>
                    {
                        var y = Mouse.GetPosition(scroll).Y;
                        var delta = y < 24 ? -12 : y > scroll.ActualHeight - 24 ? 12 : 0;
                        if (delta != 0) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + delta);
                        Preview();
                    };
                    edge.Start();
                }
            }
            Preview();
        };
        handle.LostMouseCapture += (_, _) =>
        {
            if (from < 0) return;
            edge?.Stop();
            from = -1;
            foreach (UIElement child in strip.Children) child.ClearValue(UIElement.RenderTransformProperty);
            System.Windows.Controls.Panel.SetZIndex(item, 0);
            item.Opacity = 1;
            handle.Cursor = Cursors.Hand;
        };
        handle.PreviewKeyDown += (_, e) =>
        {
            if (from < 0 || e.Key != Key.Escape) return;
            e.Handled = true;
            handle.ReleaseMouseCapture();
        };
        handle.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (from < 0) return;
            e.Handled = true; // Suppress Click even when dragged back to the original slot.
            int source = from;
            handle.ReleaseMouseCapture();
            if (source != to) Reorder?.Invoke(web, source, to);
        };
    }
#endif

    private void FitHeader()
    {
        var width = Header.ActualWidth - (_mini.IsVisible ? 76 : 0);
        _brand.Visibility = width < 1090 ? Visibility.Collapsed : Visibility.Visible;
        _exitLabel.Visibility = width < 850 ? Visibility.Collapsed : Visibility.Visible;
        foreach (Border tab in _fixed.Children)
            ((TextBlock)tab.Tag).Visibility = width < 1195 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FitTitles()
    {
        foreach (Border tab in _tabs.Children)
            ((TextBlock)tab.Tag).Visibility = _tabs.ActualWidth / _tabs.Columns < 86 ? Visibility.Collapsed : Visibility.Visible;
    }

#if INTEGRATION
    public FrameworkElement FileButton(string id, string name, bool active)
    {
        var title = Label(name, 13);
        title.MaxWidth = 175;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var open = ActionButton(title, name, id == "files" ? "fileList" : "tab", id);
        open.Foreground = active ? Accent : Dim;
        AutomationProperties.SetAutomationId(open, id == "files" ? "fileList" : "tab_" + id);
        var row = Row(open);
        if (id != "files") row.Children.Add(ActionButton(Icon("x", 14), "关闭 " + name, "close", id, 4));
        return new Border { Child = row, CornerRadius = new CornerRadius(7),
            Background = active ? Selected : Brushes.Transparent, Margin = new Thickness(2) };
    }
#endif

    internal static Border Badge(JsonElement entry, double size)
    {
        var text = Label(entry.GetProperty("letter").GetString()!, size == 16 ? 10.5 : size == 20 ? 13 : 17);
        text.FontWeight = FontWeights.Bold;
        text.Foreground = new SolidColorBrush(Color.FromRgb(16, 39, 57));
        return new Border
        {
            Width = size, Height = size, Child = text, CornerRadius = new CornerRadius(size * 0.28),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush((Color)System.Windows.Media.ColorConverter.ConvertFromString(entry.GetProperty("color").GetString()!))
        };
    }

    private Button RailButton(FrameworkElement icon, string label, string action, string value = "")
    {
        var text = Label(label, 11.5);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.MaxWidth = 66;
        text.Margin = new Thickness(0, 7, 0, 0);
        var button = ActionButton(new StackPanel { Children = { icon, text } }, label, action, value);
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
        var mask = new Border { Width = size, Height = size, OpacityMask = new ImageBrush(image.Source) };
        mask.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Foreground")
            { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return mask;
    }

    private static Border Divider() => new() { Background = Line, Height = 21, Width = 1, Margin = new Thickness(6, 0, 6, 0) };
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
