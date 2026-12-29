#if INTEGRATION
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using focus_desktop.Services;
using FirstLoad = focus_desktop.Services.WebTabService.FirstLoad;
using Forms = System.Windows.Forms;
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
    private readonly Dictionary<string, SiteCatalog.SiteDef> _siteTabs = new();
    private string _readingTab = "files";
    private (string Selected, List<Tab> Tabs)? _fileStripState;
    private readonly TextBlock _opening = new()
    {
        FontSize = 16, Foreground = Brushes.White, MaxWidth = 480,
        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
    };
    private readonly Button _retryTab = new() { Content = "重新打开", Margin = new Thickness(0, 18, 0, 0) };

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
        _retryTab.Style = (Style)FindResource("NavBtn");
        _retryTab.HorizontalAlignment = HorizontalAlignment.Center;
        _retryTab.Click += (_, _) =>
        {
            var tab = NavigationTabs.FirstOrDefault(t => t.Id == _activeTab);
            if (tab?.ContentState is not (FirstLoad.Failed or FirstLoad.Slow)) return;
            if (tab.View == null) { ActivateTab(tab.Id); return; }
            tab.FirstNavigation = null;
            tab.ContentState = FirstLoad.Loading;
            DisplayTab(tab);
            tab.View.CoreWebView2.Navigate(tab.OpenAddress ?? tab.InitialUrl);
        };
        WebHost.Children.Insert(0, new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { _opening, _retryTab }
        });
        SystemControlsHost.Child = null;
        var power = (StackPanel)TopPower.Parent;
        TopPower.FontSize = 12;
        ((StackPanel)power.Parent).Children.Remove(power);
        _bars = new PreviewBars((action, id) =>
        {
#if FULL_DESKTOP
            if (DesktopNavigationDetached && (action is "tab" or "fileList" ||
                action == "close" && id == _activeTab && _softwareWindows?.ExternalRequested != true))
            {
                ReturnToFocusDesk();
            }
#endif
            switch (action)
            {
                case "tab": ActivateTab(id == "files" ? _readingTab : id); break;
                case "fileList": ActivateTab("files"); break;
                case "close": CloseTabById(id); break;
                case "add": ShowNewTabMenu(); break;
                case "settings": settings(); break;
                case "app": _ = ActivateSoftwareAsync(id); break;
                case "exit": ExitButton_Click(this, new RoutedEventArgs()); break;
            }
        }, _systemControls.Host, power, _softwareNotice);
#if FULL_DESKTOP
        _bars.Reorder = ReorderNavigation;
        _bars.OutsideSettings = () =>
        {
            if (_homeReady && _activeTab == "home") PostHome(new { type = "closeSettings" });
        };
#endif
        _bars.Sidebar.Width = 88;
        RefreshNavigation("");
    }

#if FULL_DESKTOP
    private void ReorderNavigation(bool web, int from, int to)
    {
        if (from == to) return;
        try
        {
            var settings = LoadNavigationSettings();
            if (web)
            {
                var tabs = NavigationTabs.Where(t => !IsFile(t)).ToList();
                var source = tabs[from];
                var target = tabs[to];
                tabs.RemoveAt(from);
                tabs.Insert(to, source);
                // Duplicate tabs are session-only. Persist each configured site just once.
                if (settings.Sites is { Count: > 0 } sites)
                {
                    var order = tabs.Select(t => _siteTabs[t.Id].TabKey).Distinct()
                        .Index().ToDictionary(pair => pair.Item, pair => pair.Index, StringComparer.OrdinalIgnoreCase);
                    int Rank(string id) => order.GetValueOrDefault(id, int.MaxValue);
                    settings.Sites = sites.OrderBy(s => Rank(s.Id)).ToList();
                    settings.Save();
                    _sites = _sites.OrderBy(s => Rank(s.TabKey)).ToList();
                }
                _web!.MoveTab(source, target);
            }
            else
            {
                var apps = settings.ExternalApps!.OrderBy(e => e.Order).ToList();
                var app = apps[from];
                apps.RemoveAt(from);
                apps.Insert(to, app);
                for (int i = 0; i < apps.Count; i++) apps[i].Order = i;
                settings.ExternalApps = apps;
                settings.Save();
                _softwareEntries = apps;
                _focus.RefreshDockSettings(apps);
                PostHome(new { type = "softwareChanged", settings = SettingsInfo() });
            }
            DrawNavigation();
        }
        catch (Exception ex)
        {
            CrashReporter.Write(ex, "navigation-order");
            SetSoftwareNotice("未能保存排序，请检查配置。");
        }
    }
#endif

    private void RegisterNavigationSites()
    {
        _hostPanel!.ClientSizeChanged += (_, _) => _web!.FitActiveView();
        _hostPanel.ControlAdded += (_, e) =>
        {
            if (e.Control is Microsoft.Web.WebView2.WinForms.WebView2 view)
                view.KeyDown += NavigationWebKeyDown;
        };
        foreach (var site in _sites.Take(SiteLimit)) RegisterSite(site);
        DrawNavigation();
    }

    private void RefreshNavigation(string mini) =>
        _bars.UpdateClock(DateTime.Now.ToString("HH:mm"), _activeTab == "home"
#if FULL_DESKTOP
            && _activeSoftware == ""
#endif
            ? "" : mini);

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
            active, external = _activeSoftware,
            apps = _softwareEntries.Select(a => Badge(a.Id, a.DisplayName)),
            tabs = NavigationTabs.Where(t => !IsFile(t)).Select(t => Badge(t.Id, t.Title))
        }));
        var files = NavigationTabs.Where(IsFile).ToList();
        if (active != "files" || files.Count == 0)
        {
            _fileStrip.Visibility = Visibility.Collapsed;
            if (files.Count == 0)
            {
                _fileStripState = null;
                _fileStrip.Content = null;
            }
            return;
        }
        _fileStrip.Visibility = Visibility.Visible;
        // Software foreground changes do not affect the reading tabs.
        if (_fileStripState is { } previous && previous.Selected == _activeTab && files.SequenceEqual(previous.Tabs)) return;
        _fileStripState = (_activeTab, files);
        var row = new WrapPanel();
        row.Children.Add(_bars.FileButton("files", "文件列表", _activeTab == "files"));
        foreach (var file in files)
            row.Children.Add(_bars.FileButton(file.Id, file.Title, file.Id == _activeTab));
        _fileStrip.Content = row;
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
        _bars.LoadSiteIcon(id, site.Url);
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

    private Popup? _siteMenu;

    private void ShowNewTabMenu()
    {
        if (_siteMenu?.IsOpen == true) { _siteMenu.IsOpen = false; return; }
        var full = _siteTabs.Count >= SiteLimit;
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(TidePopup.Header(new TextBlock { Text = "新建标签页" },
            new TextBlock { Text = $"{_siteTabs.Count} / {SiteLimit}" }));
        if (full) panel.Children.Add(new TextBlock { Text = "已达上限，关闭一个网页后可新建",
            Foreground = TidePopup.Dim, FontSize = 12, Margin = new Thickness(4, 0, 0, 8) });
        var items = new StackPanel();
        panel.Children.Add(new ScrollViewer { Content = items, MaxHeight = 320,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var menu = _siteMenu = TidePopup.Create(panel);
        foreach (var site in _sites)
        {
            bool open = _siteTabs.Values.Any(s => s.TabKey == site.TabKey);
            bool enabled = !full || open;
            var action = !enabled ? "已满" : !open ? "打开" : !full && site.AllowMulti ? "新开" : "切换";
            var badge = PreviewBars.Badge(JsonSerializer.SerializeToElement(Badge(site.TabKey, site.Title)), 20);
            var item = TidePopup.SiteButton(badge, site.Title, action, enabled);
            if (Uri.TryCreate(site.Url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                new NavigationIcons(uri.GetLeftPart(UriPartial.Authority)).Attach(item, badge);
            item.Click += (_, _) =>
            {
                menu.IsOpen = false;
                OpenSite(site, !full);
#if FULL_DESKTOP
                if (DesktopNavigationDetached) ReturnToFocusDesk();
#endif
            };
            items.Children.Add(item);
        }
        menu.Closed += (_, _) => { if (_siteMenu == menu) _siteMenu = null; };
        menu.Opened += (_, _) => items.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                menu.IsOpen = false;
#if FULL_DESKTOP
                if (_softwareWindows?.HasSelectedWindow == true) _softwareWindows.RestoreSelectedWindow();
                else
#endif
                _bars.AddButton.Focus();
            }
            else if (e.Key is Key.Up or Key.Down)
                (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(
                    e.Key == Key.Up ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
            else return;
            e.Handled = true;
        };
        TidePopup.Show(menu, _bars.AddButton);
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
        var index = NavigationTabs.TakeWhile(t => t.Id != id).Count();
        if (!_web.CloseTab(id)) return;
        bool site = _siteTabs.Remove(id);
        if (site) _bars.ForgetSiteIcon(id);
        if (_readingTab == id) _readingTab = "files";
        if (_activeTab != id) { DrawNavigation(); return; }
        // Prefer a loaded neighbour without opening unvisited sites.
        var next = _web.Tabs.Skip(index).Concat(_web.Tabs.Take(index).Reverse())
            .FirstOrDefault(t => IsFile(t) != site && t.View != null && t.ContentState == FirstLoad.Ready);
        // Closing the page behind an external app must not cancel that app's activation.
        SelectTab(next?.Id ?? (site ? "home" : "files"), keepSoftware: true);
    }

    private void Nav_Files_Click(object sender, RoutedEventArgs e) => ActivateTab(_readingTab);

    private void TrackFirstLoad(Tab tab)
    {
        var view = tab.View!;
        var core = view.CoreWebView2;
        tab.ContentState = FirstLoad.Loading;
        if (_activeTab == tab.Id) DisplayTab(tab);
        tab.FirstNavigation = null;
        bool errorPage = false;
        core.NavigationStarting += async (_, e) =>
        {
            if (tab.View != view || tab.ContentState is not (FirstLoad.Loading or FirstLoad.Slow)) return;
            errorPage = false;
            var id = e.NavigationId;
            if (tab.FirstNavigation == id) return;
            tab.FirstNavigation = id;
            await Task.Delay(TimeSpan.FromSeconds(12));
            if (_closed || tab.View != view || tab.FirstNavigation != id || tab.ContentState != FirstLoad.Loading) return;
            tab.ContentState = FirstLoad.Slow;
            if (tab.Id == _activeTab) DisplayTab(tab);
        };
        core.ContentLoading += (_, e) => { if (e.NavigationId == tab.FirstNavigation) errorPage = e.IsErrorPage; };
        core.DOMContentLoaded += (_, e) => Finish(e.NavigationId, !errorPage);
        core.NavigationCompleted += (_, e) => Finish(e.NavigationId, e.IsSuccess);

        void Finish(ulong id, bool success)
        {
            if (_closed || tab.View != view || tab.ContentState is not (FirstLoad.Loading or FirstLoad.Slow)
                || id != tab.FirstNavigation) return;
            tab.ContentState = success ? FirstLoad.Ready : FirstLoad.Failed;
            if (tab.Id == _activeTab) DisplayTab(tab);
        }
    }

    private void DisplayTab(Tab tab)
    {
        bool ready = tab.View != null && tab.ContentState == FirstLoad.Ready;
        WfHost.Visibility = ready ? Visibility.Visible : Visibility.Hidden;
        _opening.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        bool failed = tab.ContentState == FirstLoad.Failed;
        bool slow = tab.View != null && tab.ContentState == FirstLoad.Slow;
        _retryTab.Visibility = failed || slow ? Visibility.Visible : Visibility.Collapsed;
        if (ready) return;
        _opening.Text = failed
            ? $"无法打开「{tab.Title}」\n" + (IsFile(tab) ? "请检查文件是否仍在学习目录中。" : "请检查网络连接或稍后重试。")
            : slow ? $"「{tab.Title}」加载较慢，可以继续等待或重新打开。"
            : tab.ReturnedToEntry ? "无法恢复原页面，正在重新打开入口…"
            : $"正在打开「{tab.Title}」…";
    }

    private void ActivateTab(string id) => SelectTab(id, keepSoftware: false);

    private async void SelectTab(string id, bool keepSoftware)
    {
        var tab = NavigationTabs.FirstOrDefault(t => t.Id == id);
        if (tab == null && id is not ("home" or "files")) return;
        if (!keepSoftware)
        {
            _softwareWindows?.CancelRequests();
            SetSoftwareNotice("");
        }
        long request = ++_selection;
#if FULL_DESKTOP
        if (id != "home") _bars.OutsideSettings?.Invoke();
#endif
        _activeTab = id;
        if (id == "files" || tab != null && IsFile(tab)) _readingTab = id;
        HomeView.Visibility = id == "home" ? Visibility.Visible : Visibility.Hidden;
        FilesView.Visibility = id == "files" ? Visibility.Visible : Visibility.Collapsed;
        if (tab != null)
        {
            if (tab.View == null) tab.ContentState = FirstLoad.Loading;
            DisplayTab(tab);
        }
        WebHost.Visibility = tab != null ? Visibility.Visible : Visibility.Hidden;
        _web?.Activate(tab?.Id);
        DrawNavigation();
        OnNavigationChanged();
        if (id == "files") RenderFiles();
        if (tab == null || tab.View != null) return;
        try
        {
            await _web!.EnsureTabAsync(id, _hostPanel!);
            if (request != _selection || !_web.Tabs.Contains(tab)) return;
            DisplayTab(tab);
            _web.Activate(id);
        }
        catch (Exception ex)
        {
            if (request != _selection || !_web!.Tabs.Contains(tab)) return;
            tab.ContentState = FirstLoad.Failed;
            DisplayTab(tab);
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
        if (!(key == Key.Tab || (!shift && key is Key.W or Key.T or >= Key.D1 and <= Key.D7)))
            return false;
        // WebView2 加速键回调会阻塞浏览器进程，退出回调后再切换或销毁控件。
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            if (key == Key.W) { CloseTabById(_activeTab); return; }
            if (key == Key.T) { ShowNewTabMenu(); return; }
            List<string> order = ["home", "files", .. NavigationTabs.Where(t => !IsFile(t)).Select(t => t.Id)];
            int index = key == Key.Tab
                ? (order.IndexOf(TopTab) + (shift ? -1 : 1) + order.Count) % order.Count
                : key - Key.D1;
            if (index < order.Count) ActivateTab(order[index] == "files" ? _readingTab : order[index]);
        });
        return true;
    }
}
#endif
