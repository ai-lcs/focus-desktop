#if INTEGRATION
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using focus_desktop.Services;
using Forms = System.Windows.Forms;
using MenuItem = System.Windows.Controls.MenuItem;
using Tab = focus_desktop.Services.WebTabService.TabInfo;

namespace focus_desktop;

public partial class MainWindow
{
    private const int SiteLimit = 5;
    private PreviewBars _bars = null!;
    private readonly ScrollViewer _fileStrip = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        MaxHeight = 110,
        Visibility = Visibility.Collapsed
    };
    private bool _railVisible = true;
#if DESKTOP_ALPHA
    private bool HomeRailReserved => _desktopDock?.RailReserved ?? _railVisible;
#else
    private bool HomeRailReserved => _railVisible;
#endif
    private readonly Dictionary<string, SiteCatalog.SiteDef> _siteTabs = new();

    private void InitSites(AppSettings cfg)
    {
        _sites = SiteCatalog.ResolveSites(cfg);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _sites.Count; i++)
        {
            var site = _sites[i];
            var title = site.Id switch { "bili" => "Bilibili", "chatgpt" => "ChatGPT", _ => site.Title };
            var name = title;
            for (int n = 2; !names.Add(name); n++) name = $"{title} {n}";
            _sites[i] = site with { Title = name };
        }
        SiteCatalog.ComputeEffectiveDomains(cfg, out var whitelist, out var login);
        cfg.Whitelist = whitelist;
        cfg.LoginDomains = login;
    }

    private void InitNavigation(Action settings)
    {
        SystemControlsHost.Child = null;
        var power = (StackPanel)TopPower.Parent;
        TopPower.FontSize = 12;
        ((StackPanel)power.Parent).Children.Remove(power);
        _bars = new PreviewBars((action, id) =>
        {
#if DESKTOP_ALPHA
            if (DesktopNavigationDetached && action is "back" or "tab" or "close" or "add" or "settings" or "exit")
            {
                _softwareWindows?.CancelRequests();
                _activeSoftware = "";
                ReturnToFocusDesk();
                DrawNavigation();
            }
#endif
            switch (action)
            {
                case "back": ActivateTab("home"); break;
                case "tab": ActivateTab(id); break;
                case "close": CloseTabById(id); break;
                case "add": ShowNewTabMenu(); break;
                case "settings": settings(); break;
                case "app": _ = ActivateSoftwareAsync(id); break;
                case "rail": ToggleRail(); break;
                case "exit": ExitButton_Click(this, new RoutedEventArgs()); break;
            }
        }, _systemControls.Host, power);
        _bars.Sidebar.Width = 88;
        RefreshNavigation("");
    }

    private void RegisterNavigationSites()
    {
        _hostPanel!.ControlAdded += (_, e) =>
        {
            if (e.Control is Microsoft.Web.WebView2.WinForms.WebView2 view)
                view.KeyDown += NavigationWebKeyDown;
        };
        foreach (var site in _sites.Take(SiteLimit)) RegisterSite(site);
        DrawNavigation();
    }

    private void RefreshNavigation(string mini) =>
        _bars.UpdateClock(DateTime.Now.ToString("HH:mm"), _activeTab == "home"
#if DESKTOP_ALPHA
            && _activeSoftware == ""
#endif
            ? "" : mini);

    private void ToggleRail()
    {
#if DESKTOP_ALPHA
        if (_desktopDock?.RailAnimating == true) return;
#endif
        _railVisible = !_railVisible;
        _bars.SetRailVisible(_railVisible);
        if (_homeReady) PostHome(new { type = "rail", rail = _railVisible });
        else SyncHome();
#if DESKTOP_ALPHA
        _desktopDock?.AnimateRail(_railVisible);
#endif
    }

    private static object Badge(string id, string name)
    {
        // 与 A2 badge(name) 使用相同的码点、32 位哈希和色板。
        string[] colors = ["#ffb987", "#efb1ff", "#baaeff", "#8de0e4", "#ff9cbd", "#c2e995",
            "#92c2ff", "#ffd28b", "#86bcff", "#ffa999", "#9baeff", "#78e2cb"];
        uint hash = 0;
        string? letter = null;
        foreach (var c in name.EnumerateRunes())
        {
            hash = unchecked(hash * 31 + (uint)c.Value);
            if (letter == null && (Rune.IsLetter(c) || Rune.IsNumber(c)))
                letter = Rune.ToUpperInvariant(c).ToString();
        }
        return new { id, name, letter = letter ?? "•", color = colors[hash % colors.Length] };
    }

    private IEnumerable<Tab> NavigationTabs => _web?.Tabs ?? [];
    private bool IsFile(Tab tab) => !_siteTabs.ContainsKey(tab.Id);
    private string TopTab => _activeTab == "home" || _siteTabs.ContainsKey(_activeTab) ? _activeTab : "files";

    private void DrawNavigation()
    {
        var active = TopTab;
        _bars.Update(JsonSerializer.SerializeToElement(new
        {
            rail = _railVisible, active, external = _activeSoftware,
            apps = _softwareEntries.Select(a => Badge(a.Id, a.DisplayName)),
            tabs = NavigationTabs.Where(t => !IsFile(t)).Select(t => Badge(t.Id, t.Title))
        }));
        var files = NavigationTabs.Where(IsFile).ToList();
        if (active != "files" || files.Count == 0)
        {
            _fileStrip.Visibility = Visibility.Collapsed;
            _fileStrip.Content = null;
            return;
        }
        var row = new WrapPanel();
        row.Children.Add(_bars.FileButton("files", "文件列表", _activeTab == "files"));
        foreach (var file in files)
            row.Children.Add(_bars.FileButton(file.Id, file.Title, file.Id == _activeTab));
        _fileStrip.Content = row;
        _fileStrip.Visibility = Visibility.Visible;
        int index = files.FindIndex(t => t.Id == _activeTab) + 1;
        ((FrameworkElement)row.Children[index]).Loaded += (sender, _) => ((FrameworkElement)sender).BringIntoView();
    }

    private string RegisterSite(SiteCatalog.SiteDef site)
    {
        // 自定义配置可能使用固定页名或 pdf- 前缀，内部标签不能与之冲突。
        string key = site.TabKey;
        if (key is "home" or "files" || key.StartsWith("pdf-", StringComparison.Ordinal))
            key = "site-" + key;
        string id = key, name = site.Title;
        for (int n = 2; NavigationTabs.Any(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)
                 || !IsFile(t) && t.Title == name) || _sites.Any(s => s != site && s.Title == name); n++)
        {
            id = $"{key}-{n}";
            name = $"{site.Title} {n}";
        }
        _web!.RegisterTab(id, name, site.Url);
        _siteTabs.Add(id, site);
        if (_homeReady) _bars.LoadSiteIcon(id, site.Url);
        return id;
    }

    private void NavOrOpen(string siteId)
    {
        if (siteId is "home" or "files") { ActivateTab(siteId); return; }
        if (_sites.FirstOrDefault(s => s.TabKey == siteId) is { } site) OpenSite(site, false);
    }

    private void OpenSite(SiteCatalog.SiteDef site, bool newTab)
    {
        if (_web == null || _hostPanel == null) { ShowBlocked("网页组件未就绪"); return; }
        var existing = _siteTabs.FirstOrDefault(p => p.Value.TabKey == site.TabKey).Key;
        if (existing != null && (!newTab || !site.AllowMulti)) ActivateTab(existing);
        else if (_siteTabs.Count >= SiteLimit) ShowBlocked("已打开 5 个网页，请先关闭一个");
        else ActivateTab(RegisterSite(site));
    }

    private void ShowNewTabMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = _bars.AddButton, Placement = PlacementMode.Bottom };
        bool full = _siteTabs.Count >= SiteLimit;
        if (full) menu.Items.Add(new MenuItem { Header = "已打开 5 个网页，请先关闭一个", IsEnabled = false });
        foreach (var site in _sites)
        {
            bool open = _siteTabs.Values.Any(s => s.TabKey == site.TabKey);
            var action = !open ? "打开" : site.AllowMulti ? "新开" : "切换";
            var item = new MenuItem { Header = $"{action}   {site.Title}", IsEnabled = !full || open && !site.AllowMulti };
            item.Click += (_, _) => OpenSite(site, true);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void RegisterAndSelect(string id, string title, string url)
    {
        var name = title;
        for (int n = 2; NavigationTabs.Any(t => IsFile(t) && t.Title == name); n++)
            name = $"{title} {n}";
        _web!.RegisterTab(id, name, url);
        ActivateTab(id);
    }

    private void CloseTabById(string id)
    {
        if (id is "home" or "files" || _web == null) return;
        if (!_web.CloseTab(id)) return;
        bool site = _siteTabs.Remove(id);
        if (site) _bars.ForgetSiteIcon(id);
        // 与 A2 一致，关闭网页不自动访问相邻的未加载站点。
        if (_activeTab == id) ActivateTab(site ? "home" : "files");
        else DrawNavigation();
    }

    private void Nav_Files_Click(object sender, RoutedEventArgs e) => ActivateTab("files");

    private async void ActivateTab(string id)
    {
        var tab = NavigationTabs.FirstOrDefault(t => t.Id == id);
        if (tab == null && id is not ("home" or "files")) return;
        _softwareWindows?.CancelRequests();
        SetSoftwareNotice("");
        long request = ++_selection;
        _activeTab = id;
        HomeView.Visibility = id == "home" ? Visibility.Visible : Visibility.Collapsed;
        FilesView.Visibility = id == "files" ? Visibility.Visible : Visibility.Collapsed;
        WebHost.Visibility = tab?.View != null ? Visibility.Visible : Visibility.Collapsed;
        _web?.Activate(tab?.Id);
        DrawNavigation();
        OnNavigationChanged();
        if (id == "files") RenderFiles();
        if (tab == null || tab.View != null) return;
        try
        {
            await _web!.EnsureTabAsync(id, _hostPanel!);
            if (request != _selection || !_web.Tabs.Contains(tab)) return;
            WebHost.Visibility = Visibility.Visible;
            _web.Activate(id);
        }
        catch (Exception ex)
        {
            if (request != _selection || !_web!.Tabs.Contains(tab)) return;
            ActivateTab(IsFile(tab) ? "files" : "home");
            ShowBlocked($"页面启动失败，请点击标签重试：{ex.Message}");
            CrashReporter.Write(ex, "lazy-tab");
        }
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)
            && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            e.Handled = HandleNavigationKey(e.Key);
    }

    private void NavigationWebKeyDown(object? sender, Forms.KeyEventArgs e)
    {
        if (e.Control && !e.Alt) e.Handled = HandleNavigationKey(KeyInterop.KeyFromVirtualKey(e.KeyValue));
    }

    private bool HandleNavigationKey(Key key)
    {
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (!(key == Key.Tab || (shift ? key == Key.S : key is Key.W or Key.T or >= Key.D1 and <= Key.D7)))
            return false;
        // WebView2 加速键回调会阻塞浏览器进程，退出回调后再切换或销毁控件。
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            if (key == Key.S) { ToggleRail(); return; }
            if (key == Key.W) { CloseTabById(_activeTab); return; }
            if (key == Key.T) { ShowNewTabMenu(); return; }
            List<string> order = ["home", "files", .. NavigationTabs.Where(t => !IsFile(t)).Select(t => t.Id)];
            int index = key == Key.Tab
                ? (order.IndexOf(TopTab) + (shift ? -1 : 1) + order.Count) % order.Count
                : key - Key.D1;
            if (index < order.Count) ActivateTab(order[index]);
        });
        return true;
    }
}
#endif
