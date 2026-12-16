using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Controls.Primitives;
using focus_desktop.Services;
using Forms = System.Windows.Forms;
using WpfButton = System.Windows.Controls.Button;

namespace focus_desktop;

public partial class MainWindow : Window
{
    internal const int WmPrepareUninstall = 0x8000 + 0x5A1;
    internal const int WmQueryPrepareUninstall = 0x8000 + 0x5A2;

    private readonly AppOptions _options;
    private readonly FocusModeService _focus;
    private readonly DispatcherTimer _clock = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly FocusClock _pomoClock;
    private FocusSession Session => PomoControl.Session;

    // ---- Web 层 ----
    private WebTabService? _web;
    private readonly Dictionary<string, WpfButton> _tabButtons = new();
    private System.Windows.Forms.Panel? _hostPanel;
    private string _activeTab = "home";
    private long _selection;
    private bool _promptingForReload;
    private int _pdfCount; // PDF 多开计数

    // ---- 站点（Public v1 数据驱动：唯一真相 = SiteCatalog.ResolveSites(cfg)） ----
    private List<SiteCatalog.SiteDef> _sites = new();
    private readonly Dictionary<string, string> _siteIcons = new(StringComparer.OrdinalIgnoreCase);

    // ---- 文件浏览 ----
    private string _filesRoot;
    private string _currentDir;

    private bool _recoveryExitDone;
    internal event Action? PersistentNavigationRequested;
    private bool _headerDetached;
    private readonly SystemControls _systemControls;

    internal FrameworkElement DetachHeader()
    {
        MainLayout.Children.Remove(PersistentHeader);
        MainLayout.RowDefinitions[0].Height = new GridLength(0);
        _headerDetached = true;
        InlineClockRegion.Visibility = Visibility.Collapsed;
        return PersistentHeader;
    }

    internal void RestoreHeader()
    {
        if (!_headerDetached) return;
        MainLayout.Children.Add(PersistentHeader);
        MainLayout.RowDefinitions[0].Height = new GridLength(44);
        _headerDetached = false;
        InlineClockRegion.Visibility = Visibility.Visible;
    }

#if DESKTOP_ALPHA
    public MainWindow(AppOptions options, FocusModeService focus, WebTabService web, AppSettings cfg)
        : this(options, focus, cfg, new HomeBrowser(web)) { }
#elif INTEGRATION
    public MainWindow(AppOptions options, FocusModeService focus, WebTabService? web = null)
        : this(options, focus, PreviewSettings(), new HomeBrowser(web ?? new WebTabService())) { }

    private static AppSettings PreviewSettings()
    {
        var cfg = AppSettings.LoadOrDefault(out var status);
        if (status != AppSettings.ConfigLoadStatus.Valid || !cfg.IsConfigured())
            throw new InvalidDataException("预览配置无效，已保留原文件。请检查 preview-data/config.json。");
        return cfg;
    }
#endif
#if INTEGRATION
    private MainWindow(AppOptions options, FocusModeService focus, AppSettings cfg, HomeBrowser home)
#else
    public MainWindow(AppOptions options, FocusModeService focus)
#endif
    {
        _options = options;
        _focus = focus;
#if INTEGRATION
        StartupProbe.Mark("windowConstructed");
        _web = home.Web;
        _homeViewport = home.Viewport;
#if DESKTOP_ALPHA
        _exitPhrase = cfg.ExitPhrase;
        _web.FrozenSettings = cfg;
#endif
        _ = AttachHomeAsync(home);
        StartupProbe.Mark("xamlStart");
#endif
        InitializeComponent();
#if INTEGRATION
        StartupProbe.Mark("xamlEnd");
#endif
        _systemControls = new SystemControls();
        SystemControlsHost.Child = _systemControls.Host;
        WindowTransitions.Disable(this);
        TabBar.PreviewMouseLeftButtonDown += (_, _) => { if (_headerDetached) PersistentNavigationRequested?.Invoke(); };
        ExitButton.PreviewMouseLeftButtonDown += (_, _) => { if (_headerDetached) PersistentNavigationRequested?.Invoke(); };

#if !INTEGRATION
        var cfg = AppSettings.LoadOrDefault();
#endif
        _firstRunWizardPending = !cfg.IsConfigured() && !cfg.IsLegacyConfig();
        _filesRoot = cfg.StudyFolder;
        _currentDir = _filesRoot;
        InitSites(cfg); // Public v1：站点集/图标/有效域名全部由 SiteCatalog 从配置解析（不再硬编码）

        // 铺满主屏（单显示器项目，按用户决策不做多屏）。
        // 关键坑（2026-08-30 实测）：本机 WPF 逻辑尺寸≈物理尺寸的 2 倍（DPI 200% 感知），
        // 手动设 Width/Height=PrimaryScreen* 只改窗口物理矩形，内容仍按逻辑坐标布局
        // → 右栏卡片全部落在物理屏幕外（UIA 矩形 L=1656 > 屏宽 1280）。
        // 修法：Maximized 让 WPF/DWM 自己对齐屏幕，内容布局自适应；无边框全屏效果不变。
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        // 预览/首次配置：普通可切换窗口，方便用户在浏览器中复制网址。
#if DESKTOP_ALPHA
        Topmost = false;
        WindowState = WindowState.Maximized;
#else
        if (options.Preview || _firstRunWizardPending)
        {
            Topmost = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = Math.Min(1280, SystemParameters.PrimaryScreenWidth - 80);
            Height = Math.Min(800, SystemParameters.PrimaryScreenHeight - 80);
        }
        else
        {
            Topmost = true;
            WindowState = WindowState.Maximized;
        }

#endif
        if (options.Dev || options.Preview)
        {
            DevBadge.Visibility = Visibility.Visible;
            DevBadgeText.Text = options.Preview ? "预览" : "DEV";
        }

        // 专注语（config.json focusQuote 可改）
        FocusQuote.Text = cfg.FocusQuote;

        // 番茄钟（桌面版设计控件，自带环形进度/模式按钮/蜂鸣）
#if DESKTOP_ALPHA
        PomoControl.SetPreviewMode(true);
#else
        PomoControl.SetPreviewMode(options.Preview || options.Dev || _firstRunWizardPending);
#endif
        PomoControl.LoadConfig(cfg);

        _pomoClock = new FocusClock(Session);
        _clock.Tick += (_, _) => RefreshClock();
        RefreshClock();
        _clock.Start();
#if INTEGRATION
        StartupProbe.Mark("homeStart");
        InitializeHome(cfg);
        Loaded += (_, _) => StartupProbe.Mark("layout");
#else
        _timer.Tick += (_, _) => RefreshFreeTimer();
        Loaded += async (_, _) => await InitAsync();
#endif
        Closing += (_, e) =>
        {
            if (!_recoveryExitDone)
            {
                try { _focus.Exit(); } catch { }
                _recoveryExitDone = true;
            }
        };
        Closed += (_, _) =>
        {
            ++_selection;
            _systemControls.Dispose();
            _clock.Stop();
            _timer.Stop();
            _pomoClock.Dispose();
#if INTEGRATION
            CloseHome();
#else
            WebTabService.TitleChanged -= OnTabTitleChanged;
#endif
            _ready.TrySetCanceled();
            WebTabService.Blocked -= OnBlocked;
            _web?.Dispose();
        };
    }

    private TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal async Task EnterWhenReadyAsync(Func<Task> enter)
    {
        var pending = _ready;
        if (!await pending.Task.WaitAsync(TimeSpan.FromSeconds(15)) || pending != _ready || !IsVisible
            || !IsLoaded || !ExitButton.IsEnabled)
            throw new InvalidOperationException("首页或退出入口尚未准备好。");
#if DESKTOP_ALPHA
        if (!CanEnterDesktop) throw new InvalidOperationException("首页或退出入口尚未就绪。");
#elif INTEGRATION
        if (!_homeReady || !_bars.Header.IsVisible || !_bars.Header.IsEnabled)
            throw new InvalidOperationException("首页已失去响应。");
#endif
        await enter();
    }

    private void RefreshClock()
    {
        var now = DateTime.Now;
        BigClock.Text = InlineClock.Text = now.ToString("HH:mm");
        ClockDate.Text = now.ToString("M月d日 dddd");
        UpdatePowerStatus();
        _clock.Interval = TimeSpan.FromTicks(TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute);
    }

    private bool _firstRunWizardPending;

    internal void NotifyConfigCommitted()
    {
        if (!_firstRunWizardPending) return;
        _firstRunWizardPending = false;
        PomoControl.SetPreviewMode(false);
        ApplyCommittedConfig();
    }

    internal void ConfigureDock(AppSettings settings, bool registerAppBarWhenActive)
    {
        var entries = settings.ExternalAppsConfirmed == true
            && settings.TryValidateExternalApps(out _)
                ? settings.ExternalApps ?? new List<ExternalAppEntry>()
                : new List<ExternalAppEntry>();
        _focus.ConfigureDock(this, entries, registerAppBarWhenActive);
    }

    internal void PrepareForAppBarDock()
    {
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        Left = 48;
        Top = 32;
        Width = Math.Min(640, SystemParameters.PrimaryScreenWidth / 2);
        Height = Math.Min(480, SystemParameters.PrimaryScreenHeight / 2);
    }

    internal void ApplyAppBarWorkArea(DesktopRect workArea)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0) return;

        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        var hwnd = new WindowInteropHelper(this).Handle;
        var dpi = GetWindowDpi(hwnd);
        var scale = 96d / dpi;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = workArea.Left * scale;
        Top = workArea.Top * scale;
        Width = workArea.Width * scale;
        Height = workArea.Height * scale;
    }

    private static uint GetWindowDpi(IntPtr hwnd)
    {
        try
        {
            var dpi = GetDpiForWindow(hwnd);
            return dpi == 0 ? 96u : dpi;
        }
        catch (EntryPointNotFoundException)
        {
            return 96u;
        }
    }

    internal void ApplyFocusModeBounds()
    {
        Topmost = true;
        if (_focus.TryGetAppBarLayout(out var layout)) ApplyAppBarWorkArea(layout.WorkArea);
        else WindowState = WindowState.Maximized;
    }

    /// <summary>Updates only the frozen external-app list; it does not reconfigure WebView tabs.</summary>
    internal void RefreshDockSettings(AppSettings settings)
    {
        var entries = settings.ExternalAppsConfirmed == true
            && settings.TryValidateExternalApps(out _)
                ? settings.ExternalApps ?? new List<ExternalAppEntry>()
                : new List<ExternalAppEntry>();
        _focus.RefreshDockSettings(entries);
    }

    internal void PrepareForExternalWindow() => Topmost = false;

    internal void ShowHome() => ActivateTab("home");

    private void UpdatePowerStatus()
    {
        var power = Forms.SystemInformation.PowerStatus;
        TopPower.Text = FormatPowerStatus(power.BatteryChargeStatus, power.PowerLineStatus, power.BatteryLifePercent);
#if INTEGRATION
        if (power.PowerLineStatus == Forms.PowerLineStatus.Online)
        {
            TopPower.Text = TopPower.Text.Replace("⚡ ", "");
            BatteryFill.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(99, 243, 212));
        }
        else BatteryFill.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(227, 179, 65));
#endif
        var hasBattery = power.BatteryChargeStatus != Forms.BatteryChargeStatus.Unknown
            && !power.BatteryChargeStatus.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery);
        BatteryIcon.Visibility = hasBattery ? Visibility.Visible : Visibility.Collapsed;
        BatteryFill.Width = hasBattery && power.BatteryLifePercent is >= 0 and <= 1
            ? 16 * power.BatteryLifePercent : 0;
    }

    internal static string FormatPowerStatus(Forms.BatteryChargeStatus flags, Forms.PowerLineStatus line, float percent)
    {
        if (flags == Forms.BatteryChargeStatus.Unknown)
            return "电源未知";
        if (flags.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery))
            return "交流供电";
        if (percent is >= 0 and <= 1)
            return $"{(line == Forms.PowerLineStatus.Online ? "⚡ " : "")}{Math.Round(percent * 100)}%";
        return "电量未知";
    }

    internal void ReturnToFocusDesk()
    {
        WindowTransitions.SetVisible(this, true);
        if (!IsVisible) Show();
        Topmost = _focus.IsActive;
        if (_focus.TryGetAppBarLayout(out var layout)) ApplyAppBarWorkArea(layout.WorkArea);
        else WindowState = WindowState.Maximized;
        Activate();
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }

#if DESKTOP_ALPHA
    internal void ReportFocusRecoveryError(string reason)
    {
        _focused.Stop();
        SyncHome();
        var action = RecoveryService.WasActiveLastTime()
            ? "恢复尚未确认，请退出后运行「恢复桌面」。" : "已退出专注，请重新启动。";
        MessageBox.Show($"{reason}\n\n{action}", "Focus Desk 恢复", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
#else
    internal void ReportFocusRecoveryError(string reason) =>
        MessageBox.Show($"{reason}\n\n专注锁定已退出，Focus Desk 已恢复为可操作窗口。",
            "Focus Desk 恢复", MessageBoxButton.OK, MessageBoxImage.Warning);

#endif

    /// <summary>
    /// 首配提交后把最终配置应用到当轮 UI（P0 展示层闭环）：MainWindow 在提交前构造，
    /// TabBar/首页快捷入口/Tab 注册表按默认四站生成；用户在向导里勾选/取消的站点必须
    /// 同步到当轮——注册表增删（懒加载：未激活的 tab 只删注册元数据，无控件可清）+ TabBar 重建
    /// + 首页快捷入口重建。已激活过的 WebView（用户在向导轮点开过网页）保留原控件，
    /// 其导航策略捕获的旧 cfg 在重启后按最终配置纠正（v1.0.1 已知边界）。
    /// 2026-09-02 用户实测定罪（截图）：文件页路径/专注语/背景图同样停在提交前的默认值——
    /// 一并当轮应用（文件根指向 config 的 studyFolder、专注语重读、背景图按落盘资产重铺）。
    /// </summary>
    private void ApplyCommittedConfig()
    {
        var cfg = AppSettings.LoadOrDefault(); // 最终配置已原子落盘（向导 Completed 在 Save 之后）
        InitSites(cfg);
#if !INTEGRATION
        if (_web != null)
        {
            // 注册表对齐最终站点集：删被取消的、加新勾选的（懒加载，不动控件）
            var wanted = _sites.Select(s => s.TabKey).ToHashSet();
            var current = _web.Tabs.Select(t => t.Id).ToList();
            foreach (var id in current.Where(id => !wanted.Contains(id)))
                _web.CloseTab(id);
            foreach (var s in _sites.Where(s => _web.Tabs.All(t => t.Id != s.TabKey)))
                _web.RegisterTab(s.TabKey, s.Title, s.Url);
        }
        BuildTabBar();          // 按对齐后的注册表重建 Tab 条（含 home/files 固定页）
        BuildHomeSiteButtons(); // 首页快捷入口按最终站点集重建

#endif
        // 提交后当轮刷新非站点面（截图实锤：文件页路径停在默认 Documents\Focus、专注语停在旧值）
        _filesRoot = cfg.StudyFolder;
        _currentDir = _filesRoot;
        FocusQuote.Text = cfg.FocusQuote;
        PomoControl.LoadConfig(cfg); // 番茄钟参数（v1.0.2 审计补：与站点/专注语同轮应用）
        if (_activeTab == "files") RenderFiles(); // 当前正停在文件页时立即重渲染
    }

    private void OnBlocked(string host) => Dispatcher.Invoke(() => ShowBlocked($"已拦截：{host}"));

    private async void PromptForReload(WebTabService.TabInfo tab)
    {
        if (_promptingForReload || _activeTab != tab.Id || _web == null || _hostPanel == null) return;
        _promptingForReload = true;
        var view = tab.View;
        try
        {
            if (MessageBox.Show(this, "页面暂时没有响应。重新加载可能丢失未保存的内容。是否重新加载？",
                    "Focus Desk", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes
                && _web.Tabs.Contains(tab) && tab.View == view)
                await _web.RecreateTabAsync(tab.Id, _hostPanel);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowBlocked($"恢复页面失败：{ex.Message}"); }
        finally { _promptingForReload = false; }
    }

#if !INTEGRATION
    private async Task InitAsync()
    {
        if (_options.Smoke)
        {
            // smoke 模式也初始化 Web 层（验证 WebView2 环境创建 + 四站 Tab 不炸）
            try
            {
                _web = new WebTabService();
                await _web.EnsureEnvironmentAsync();
                App.SmokeLog("smoke: web environment created");
                WebTabService.Blocked += host => App.SmokeLog($"smoke: blocked {host}");

                _hostPanel = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Fill };
                WfHost.Child = _hostPanel;

                // smoke 仍全量急切创建（高危路径必须被测）
                foreach (var s in _sites)
                    _web.RegisterTab(s.TabKey, s.Title, s.Url);
                foreach (var tab in _web.Tabs.ToList())
                    await _web.EnsureTabAsync(tab.Id, _hostPanel);
                App.SmokeLog($"smoke: {_sites.Count} web tabs created");

                BuildTabBar();
                BuildHomeSiteButtons();
            }
            catch (Exception ex)
            {
                App.SmokeLog($"smoke: web init failed: {ex.Message}");
                CrashReporter.Write(ex, "smoke-web-init");
            }

            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            t.Tick += (_, _) => { t.Stop(); Application.Current.Shutdown(); };
            t.Start();
            return;
        }

        try
        {
            _web = new WebTabService();
            await _web.EnsureEnvironmentAsync();
            WebTabService.Blocked += OnBlocked;
            WebTabService.TitleChanged += OnTabTitleChanged;
            _web.Unresponsive += PromptForReload;
            _web.RecoveryFailed += (tab, ex) =>
            {
                CrashReporter.Write(ex, "tab-recovery");
                if (_activeTab != tab.Id) return;
                ActivateTab("home");
                ShowBlocked("页面恢复失败，请重新点击标签页");
            };

            // 懒加载：只注册元数据，首次激活才建控件（启动快 + 崩溃面小）
            _hostPanel = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Fill };
            WfHost.Child = _hostPanel;

            // 向导提交前不注册站点 Tab；否则预览/默认站点会提前进入 WebView 生命周期。
            if (!_firstRunWizardPending)
            {
                foreach (var s in _sites)
                    _web.RegisterTab(s.TabKey, s.Title, s.Url);
            }

            // 面板底色=主题深灰：折叠期/切换间隙露出的 WinForms 裸底色（默认
            // SystemColors.Control=#F0F0F0）就是切换白闪的来源之一（2026-08-31 视频实锤）
            _hostPanel.BackColor = System.Drawing.Color.FromArgb(0x23, 0x26, 0x2C);

            BuildTabBar();
            BuildHomeSiteButtons(); // 首页快捷入口按解析出的站点动态生成（v0.5.x 为 XAML 硬编码四站）
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            _ready.TrySetResult(HomeView.IsLoaded && ExitButton.IsLoaded);

        }
        catch (Exception ex)
        {
            _ready.TrySetResult(false);
            App.SmokeLog($"web init failed: {ex.Message}");
            CrashReporter.Write(ex, "web-init");
            // Runtime 缺失/环境失败：中央友好卡片（不白屏死等）
            Dispatcher.Invoke(() => ShowWebErrorCard(ex.Message));
        }

        // 首次设置模式：config 不存在 → 进入设置（学习目录+登录+退出语）
        if (!AppSettings.Exists())
        {
            ShowSetupHint();
        }
    }

    // ---------------- 浏览器式 Tab 条（Home / 学习文件 / 网页 Tab 全在这切换） ----------------

    private void OnTabTitleChanged(string id, string title)
    {
        if (_tabButtons.TryGetValue(id, out var btn) && btn.Content is Border bg
            && bg.Child is System.Windows.Controls.Grid g && g.Children[0] is StackPanel sp
            && sp.Children[0] is TextBlock text)
        {
            var display = title.Length > 18 ? title[..18] : title;
            text.Text = display;
            text.ToolTip = title;
        }
    }

    /// <summary>Web 环境失败（如 Runtime 缺失）中央提示卡片。</summary>
    private void ShowWebErrorCard(string message)
    {
        var card = new Border
        {
            Background = (Brush)FindResource("PanelBrush"),
            BorderBrush = (Brush)FindResource("DangerBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(28, 20, 28, 20),
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = "网页功能暂不可用",
            FontSize = 17, FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("FgBrush"), Margin = new Thickness(0, 0, 0, 8),
        });
        sp.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 13, TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("MutedBrush"),
        });
        card.Child = sp;
        WebHost.Visibility = Visibility.Collapsed;
        // 挂到主 Grid（Row=1）中央
        if (Content is System.Windows.Controls.Grid root && root.Children.Count > 3)
            root.Children.Add(card);
        System.Windows.Controls.Grid.SetRow(card, 1);
    }

    private WpfButton MakeTabButton(string id, string title, bool closable)
    {
        // 浏览器式 Tab：圆角上缘 + 激活态顶部青绿下划线 + 可关闭 ✕（Chrome 视觉语言）
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var text = new TextBlock
        {
            Text = title,
            // 字号 12（用户 2026-08-31：固定宽 60 下保证不截断——12.5 时 DeepSeek=61px 会溢出）
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            // 用户 2026-08-31：Tab 固定宽度 60（要同时开多个 Tab，越窄越好）。
            // 字号12实测字宽：首页30/学习文件56/哔哩哔哩56/Chat GPT 55/AI Studio 54/DeepSeek 59，全部<60。
            Width = 60,
            TextAlignment = TextAlignment.Center, // 固定宽度内居中
        };
        sp.Children.Add(text);

        if (closable)
        {
            var close = new WpfButton
            {
                Content = "\u2715",
                FontSize = 10,
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(7, 0, 0, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = (Brush)FindResource("MutedBrush"),
                Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
            };
            close.Click += (_, e) => { e.Handled = true; CloseTabById(id); }; // 阻止冒泡到外层Tab按钮（否则关闭后跳走/白屏）
            sp.Children.Add(close);
        }

        var underline = new Border
        {
            Height = 2.5,
            Background = (Brush)FindResource("AccentBrush"),
            CornerRadius = new CornerRadius(1),
            Visibility = Visibility.Collapsed,
        };

        var grid = new System.Windows.Controls.Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sp.Margin = new Thickness(8, 7, closable ? 4 : 8, 6); // 收紧边距：固定 60 文字区下整体更窄
        System.Windows.Controls.Grid.SetRow(sp, 0);
        System.Windows.Controls.Grid.SetRow(underline, 1);
        grid.Children.Add(sp);
        grid.Children.Add(underline);

        var bg = new Border
        {
            CornerRadius = new CornerRadius(7, 7, 0, 0),
            Background = Brushes.Transparent,
            Child = grid,
        };

        var btn = new WpfButton
        {
            Content = bg,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 2, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = false,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(btn, $"tab_{id}");
        btn.Click += (_, _) => ActivateTab(id);
        return btn;
    }

    private void BuildTabBar()
    {
        TabBar.Children.Clear();
        _tabButtons.Clear();

        // 固定页（不可关）：Home + 学习文件（纯文字短名，用户 2026-08-31 指示：去 emoji、固定短）
        _tabButtons["home"] = MakeTabButton("home", "首页", false);
        TabBar.Children.Add(_tabButtons["home"]);
        _tabButtons["files"] = MakeTabButton("files", "学习文件", false);
        TabBar.Children.Add(_tabButtons["files"]);

        // 网页 Tab（可关）
        if (_web != null)
        {
            foreach (var t in _web.Tabs)
            {
                var btn = MakeTabButton(t.Id, t.Title, true);
                _tabButtons[t.Id] = btn;
                TabBar.Children.Add(btn);
            }
        }

        // 「+」在滚动流内紧跟最后一个 tab（浏览器式，用户 2026-08-31 指示）
        _addTabBtn = MakeAddTabButton();
        TabBar.Children.Add(_addTabBtn);
        ActivateTab("home");
    }

    /// <summary>「+」新建按钮（TabBar 滚动流内、tab 序列末尾；无 tab_ AutomationId，
    /// 不影响 TabOrder() 解析）。任何 tab 增删后调用 RefreshAddTabButton 保持其在末位。</summary>
    private WpfButton? _addTabBtn;

    private WpfButton MakeAddTabButton()
    {
        var b = new WpfButton
        {
            Content = "+",
            FontSize = 16,
            Padding = new Thickness(10, 2, 10, 3),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Foreground = (Brush)FindResource("MutedBrush"),
        };
        // 显式标记：非 tab_ 前缀，TabIdOf 会跳过它。不设 AutomationId 时 WPF 返回 ""（v0.5.4 崩因），
        // 显式设一个值可让 UIA 测试脚本稳定定位「+」（verify-tabs 也依赖此 id 找它）。
        System.Windows.Automation.AutomationProperties.SetAutomationId(b, "AddTabButton");
        b.Click += AddTabButton_Click;
        return b;
    }

    /// <summary>把「+」移回 TabBar 末位（tab 增/删后调用）。</summary>
    private void RefreshAddTabButton()
    {
        if (_addTabBtn == null) return;
        if (_addTabBtn.Parent is System.Windows.Controls.Panel p) p.Children.Remove(_addTabBtn);
        TabBar.Children.Add(_addTabBtn);
    }

    private void AddTabButton_Click(object sender, RoutedEventArgs e) => ShowNewTabMenu();

    // ---------------- 站点解析与初始化（Public v1 数据驱动） ----------------

    /// <summary>preset 站点默认图标（UI 提示字符，非品牌资产）。custom 默认 🌐。</summary>
    private static readonly IReadOnlyDictionary<string, string> DefaultSiteIcons =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["bili"] = "📺", ["chatgpt"] = "💬", ["aistudio"] = "✦", ["gemini"] = "✦", ["deepseek"] = "◈",
            ["notebooklm"] = "📔",
        };

    /// <summary>首页快捷入口显示名（v0.5.4 同款英文短名——中文长名四按钮超 480px 列宽会折行成
    /// 3+1+1 不对称布局，用户 2026-09-02「对称美学」指示恢复上一版排布）。tab 栏仍用中文短名。
    /// v1.0.4：notebooklm 显示名 Notebook（用户指示——tab 定宽下 NotebookLM 会被截断成 notebookl）。</summary>
    private static readonly IReadOnlyDictionary<string, string> HomeSiteNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["bili"] = "Bilibili", ["chatgpt"] = "ChatGPT", ["aistudio"] = "AI Studio",
            ["gemini"] = "Gemini", ["deepseek"] = "DeepSeek", ["notebooklm"] = "Notebook",
        };

    /// <summary>
    /// 从配置解析站点集（唯一入口，构造函数调用一次）：
    /// - 站点列表 = SiteCatalog.ResolveSites（legacy 配置自动展开为默认 preset）；
    /// - 有效白名单/登录域由 SiteCatalog 重算后写回 cfg（本次运行生效，不落盘）；
    /// - 图标：preset 取默认表，custom 默认 🌐（config 未来加 emoji 字段时读 cfg，暂不入 schema）。
    /// </summary>
    private void InitSites(AppSettings cfg)
    {
        _sites = SiteCatalog.ResolveSites(cfg);
        SiteCatalog.ComputeEffectiveDomains(cfg, out var wl, out var ld);
        cfg.Whitelist = wl;
        cfg.LoginDomains = ld;
        _siteIcons.Clear();
        foreach (var s in _sites)
            _siteIcons[s.TabKey] = DefaultSiteIcons.TryGetValue(s.TabKey, out var ic) ? ic : "🌐";
    }

    private string SiteIcon(string id) => _siteIcons.TryGetValue(id, out var ic) ? ic : "🌐";

    /// <summary>
    /// 首页快捷入口（HomeNavGrid，XAML 只占位）：站点 + 「学习文件」统一为等宽网格按钮。
    /// v1.0.3 用户指示（2026-09-03）：
    /// - 学习文件与网页站「享受相同地位」，不再另起一行；
    /// - 每个按钮宽度统一（UniformGrid 定宽，不随文字长度变化）；
    /// - 多行时整组居中（两行起 WrapPanel 内子组居中——UniformGrid 居中放置）；
    /// - custom 站点用简称（向导强制填写 ≤8 字符），杜绝超长按钮。
    /// </summary>
    private void BuildHomeSiteButtons()
    {
        HomeNavGrid.Children.Clear();
        HomeNavGrid.RowDefinitions.Clear();

        // 按钮统一规格：固定宽 132px（4 列内含 480px 列宽），高与旧版一致
        const double BtnW = 132;
        const int PerRow = 3;

        // 条目：站点（含学习文件，作为普通一员排在站点之后）
        var items = new List<(string Key, string Icon, string Name, Action Open)>();
        foreach (var s in _sites)
        {
            var site = s;
            var name = HomeSiteNames.TryGetValue(site.TabKey, out var hn) ? hn : site.Title;
            items.Add((site.TabKey, SiteIcon(site.TabKey), name, () => NavOrOpen(site.TabKey)));
        }
        items.Add(("files", "📂", "学习文件", () => NavOrOpen("files")));

        // 按行放进居中的 StackPanel：最后一行不足 3 个时也保持整行居中。
        HomeNavGrid.ColumnDefinitions.Clear();
        var rows = (items.Count + PerRow - 1) / PerRow;
        for (var r = 0; r < rows; r++)
        {
            HomeNavGrid.RowDefinitions.Add(new RowDefinition());
            var rowPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            System.Windows.Controls.Grid.SetRow(rowPanel, r);
            HomeNavGrid.Children.Add(rowPanel);
        }

        for (var i = 0; i < items.Count; i++)
        {
            var (key, icon, name, open) = items[i];
            var b = new WpfButton
            {
                Style = (Style)FindResource("NavBtn"),
                Content = $"{icon} {name}",
                FontSize = 14,
                Width = BtnW,
                Padding = new Thickness(0, 10, 0, 10),
                Margin = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            // 文本超长截断（custom 简称 ≤8 已在向导把关，此处兜底防溢出）
            if (b.Content is string txt && txt.Length > 12)
                b.Content = txt[..12];
            b.Click += (_, _) => open();
            var row = i / PerRow;
            ((StackPanel)HomeNavGrid.Children[row]).Children.Add(b);
        }
    }

    /// <summary>"+"新建 Tab：弹出站点选择浮层（数据源 = 解析后的站点集，数据驱动）。</summary>
    private Popup ShowNewTabMenu()
    {
        var menu = new Popup
        {
            PlacementTarget = _addTabBtn,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
        };
        var list = new Border
        {
            Background = (Brush)FindResource("PanelBrush"),
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6),
        };
        var sp = new StackPanel();
        foreach (var site in _sites)
        {
            var s = site;
            var item = new WpfButton
            {
                Content = $"{SiteIcon(s.TabKey)} {s.Title}  新标签页",
                FontSize = 13,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 1, 0, 1),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = (Brush)FindResource("FgBrush"),
                Cursor = System.Windows.Input.Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            item.Click += (_, _) =>
            {
                menu.IsOpen = false;
                OpenNewSiteTab(s.TabKey, s.Title, s.Url);
            };
            sp.Children.Add(item);
        }
        list.Child = sp;
        menu.Child = list;
        menu.IsOpen = true;
        return menu;
    }

    /// <summary>开一个新站 Tab（preset 同站可多开：GPT 两个、B站 三个…；custom 单例——
    /// tab 被关掉后从「+」菜单重开即恢复原 id，避免动态站点多开 id 的持久化管理）。</summary>
    private void OpenNewSiteTab(string baseId, string title, string url)
    {
        if (_firstRunWizardPending)
        {
            ShowBlocked("请先完成首次配置");
            return;
        }
        if (_web == null || _hostPanel == null) return;
        var site = _sites.FirstOrDefault(s => s.TabKey == baseId);
        var allowMulti = site?.AllowMulti ?? true; // 查无此站（理论不到达）按旧语义放行
        // 找未占用的 id：bili / bili-2 / bili-3 …（单例站点只取原 id）
        var id = baseId;
        var n = 1;
        while (_web.Tabs.Any(t => t.Id == id))
        {
            if (!allowMulti) { ActivateTab(baseId); return; } // 已在：直接切过去
            id = $"{baseId}-{++n}";
        }
        var tabTitle = n == 1 ? title : $"{title} {n}";
        RegisterAndSelect(id, tabTitle, url);
    }

    private void RegisterAndSelect(string id, string title, string url)
    {
        _web!.RegisterTab(id, title, url);
        AddWebTabButton(id, title);
        ActivateTab(id);
    }

    /// <summary>注册新 Tab 并立即显示在 Tab 条（PDF 多开用）。</summary>
    private void AddWebTabButton(string id, string title)
    {
        if (_tabButtons.ContainsKey(id)) return;
        var btn = MakeTabButton(id, title, true);
        _tabButtons[id] = btn;
        TabBar.Children.Add(btn);
        RefreshAddTabButton(); // 「+」保持在末位（紧跟新 tab）
    }

    /// <summary>Tab 顺序（从 Tab 条 UIA id 还原）。</summary>
    private List<string> TabOrder() =>
        TabBar.Children.OfType<WpfButton>()
              .Select(TabIdOf)
              .Where(id => id != null)
              .Select(id => id!)
              .ToList();

    /// <summary>
    /// 从 Tab 按钮提取业务 id（如 "home"/"files"/"bili"/"chatgpt"/"pdf-1"）。
    /// 契约：按钮的 AutomationId 形如 "tab_&lt;id&gt;"（见 <see cref="MakeTabButton"/>）。
    /// 防御三类输入，全部返回 null（调用方用 Where 过滤）：
    ///   ① 无 AutomationId（WPF 返回 ""，不是 null——「+」按钮即此，v0.5.4 曾因此 [4..] 越界炸死进程）；
    ///   ② AutomationId 长度 &lt; 5（无法容纳 "tab_" 前缀 + 至少 1 字符 id）；
    ///   ③ AutomationId 不以 "tab_" 开头（未来若向 TabBar 加其他按钮，不会误解析）。
    /// </summary>
    private static string? TabIdOf(WpfButton b)
    {
        var aid = System.Windows.Automation.AutomationProperties.GetAutomationId(b);
        if (string.IsNullOrEmpty(aid) || aid.Length < 5 || !aid.StartsWith("tab_", StringComparison.Ordinal))
            return null;
        return aid.Substring(4);
    }

    private void CloseTabById(string id)
    {
        if (id is "home" or "files") return; // 固定页不可关
        var order = TabOrder();
        var pos = order.IndexOf(id);
        if (_web != null && !_web.CloseTab(id))
        {
            ShowBlocked("标签页正在加载，请稍后再关闭");
            return;
        }
        if (_tabButtons.Remove(id, out var btn) && btn.Parent is System.Windows.Controls.Panel parent)
            parent.Children.Remove(btn);
        RefreshAddTabButton(); // 关 tab 后「+」仍在末位
        var next = pos >= 0 && pos < order.Count - 1 ? order[pos + 1]
                 : pos > 0 ? order[pos - 1] : "home";
        if (_activeTab == id) ActivateTab(next);
        else RefreshTabVisuals();
    }

    private void RefreshTabVisuals()
    {
        foreach (var (tid, btn) in _tabButtons)
        {
            var active = tid == _activeTab;
            if (btn.Content is not Border bg) continue;
            bg.Background = active
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0x52, 0x5E))
                : Brushes.Transparent;
            if (bg.Child is System.Windows.Controls.Grid g
                && g.Children.Count == 2
                && g.Children[0] is StackPanel sp && sp.Children[0] is TextBlock text
                && g.Children[1] is Border underline)
            {
                text.Foreground = active ? (Brush)FindResource("FgBrush") : (Brush)FindResource("MutedBrush");
                text.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                underline.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    private async void ActivateTab(string id)
    {
        var request = ++_selection;
        var tab = _web?.Tabs.FirstOrDefault(t => t.Id == id);
        if (tab == null && id is not ("home" or "files")) id = "home";
        _activeTab = id;
        if (tab != null && tab.View == null && _hostPanel != null)
        {
            OnTabTitleChanged(id, "加载中…");
            RefreshTabVisuals();
            try
            {
                await _web!.EnsureTabAsync(id, _hostPanel);
            }
            catch (OperationCanceledException) when (request != _selection || !_web!.Tabs.Contains(tab)) { return; }
            catch (Exception ex)
            {
                if (request != _selection || !_web!.Tabs.Contains(tab)) return;
                ActivateTab("home");
                ShowBlocked($"网页组件启动失败，可重新点击标签重试：{ex.Message}");
                CrashReporter.Write(ex, $"lazy-tab-{id}");
                return;
            }
            finally
            {
                if (_web!.Tabs.Contains(tab)) OnTabTitleChanged(id, tab.Title);
            }
            if (request != _selection || !_web.Tabs.Contains(tab)) return;
        }

        ApplyTabVisibility(id);
        _web?.Activate(tab?.Id);
        RefreshTabVisuals();
    }

    /// <summary>可见性只在主线程同步设置（await 前调用），竞态下由最后点击者决定。</summary>
    private void ApplyTabVisibility(string id)
    {
        HomeView.Visibility = id == "home" ? Visibility.Visible : Visibility.Collapsed;
        RefreshFreeTimer();
        FilesView.Visibility = id == "files" ? Visibility.Visible : Visibility.Collapsed;
        var isWeb = _web != null && _web.Tabs.Any(t => t.Id == id);
        WebHost.Visibility = isWeb ? Visibility.Visible : Visibility.Collapsed;

        // 从 Tab 条进入文件页也必须渲染（v0.3.0 回归：BuildTabBar 的通用 Click 只切可见性，
        // 不调 RenderFiles → 文件页永远空白 + 显示 XAML 默认 "D:\Study"）
        if (id == "files") RenderFiles();
    }

    // ---------------- 导航（首页按钮也走 ActivateTab） ----------------

    private void Nav_Files_Click(object sender, RoutedEventArgs e)
    {
        ActivateTab("files");
    }

    /// <summary>快捷入口：Tab 在就直接切，被关了就新开一个（浏览器习惯）。站点来自解析后的配置。
    /// "files" 特判：学习文件是固定页（不可关），直接切 + 重渲染列表。</summary>
    private void NavOrOpen(string siteId)
    {
        if (siteId == "files")
        {
            ActivateTab("files");
            return;
        }
        if (_firstRunWizardPending)
        {
            ShowBlocked("请先完成首次配置");
            return;
        }
        var site = _sites.FirstOrDefault(s => s.TabKey == siteId);
        if (site == null) return;
        if (_web != null && _web.Tabs.Any(t => t.Id == site.TabKey)) ActivateTab(site.TabKey);
        else OpenNewSiteTab(site.TabKey, site.Title, site.Url);
    }

    // ---------------- 自由计时器 ----------------

#endif
    private void Timer_Toggle_Click(object sender, RoutedEventArgs e) => ToggleTimer();
    private void Timer_Reset_Click(object sender, RoutedEventArgs e) => ResetTimer();

    private void ToggleTimer()
    {
        Session.ToggleFree();
        RefreshFreeTimer();
    }

    private void ResetTimer()
    {
        Session.ResetFree();
        RefreshFreeTimer();
    }

    private void RefreshFreeTimer()
    {
        _timer.IsEnabled = Session.FreeRunning && HomeView.Visibility == Visibility.Visible;
        var elapsed = Session.FreeElapsed;
        TimerBig.Text = $"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        TimerBtnToggle.Content = Session.FreeRunning ? "暂停" : Session.FreeStarted ? "继续" : "开始";
        TimerHint.Text = Session.FreeRunning ? "计时中" : Session.FreeStarted ? "已暂停" : "空格 开始/暂停";
    }

    // ---------------- 文件浏览 ----------------

    private void Files_Root_Click(object sender, RoutedEventArgs e) { _currentDir = _filesRoot; RenderFiles(); }
    private void Files_Back_Click(object sender, RoutedEventArgs e)
    {
        var parent = Path.GetDirectoryName(_currentDir);
        if (parent != null && IsUnderRoot(parent)) { _currentDir = parent; RenderFiles(); }
    }

    private bool IsUnderRoot(string dir)
    {
        var root = Path.GetFullPath(_filesRoot).TrimEnd('\\', '/');
        var d = Path.GetFullPath(dir).TrimEnd('\\', '/');
        return d == root || d.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RenderFiles();

    private int _filesRenderSeq; // 异步枚举版本号：旧结果到达时丢弃（防搜索键连打错位）

    private async void RenderFiles()
    {
        var seq = ++_filesRenderSeq;
        FilesPath.Text = _currentDir;
        if (!Directory.Exists(_filesRoot))
        {
            FileList.Items.Clear();
            // 配置已冻结（v1.0.0 Public）：学习目录在首配向导一次定型，运行期不可改。
            // 目录缺失按配置状态分流指引——configured 用户只能重装重配；向导/legacy 沿用旧文案。
            var frozen = AppSettings.LoadOrDefault().IsConfigured();
            FileList.Items.Add(new TextBlock
            {
                Text = frozen
                    ? $"学习目录不存在：{_filesRoot}\n配置已冻结（首配一次定型）。请在原路径重建该文件夹，或重装应用重新配置。"
                    : $"学习目录不存在：{_filesRoot}\n请回到向导重新指定学习目录。",
                Foreground = (Brush)FindResource("DangerBrush"),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        var keyword = SearchBox.Text.Trim();
        var dir = _currentDir;

        // 列表区立即显示"读取中"（不阻塞 UI 线程）
        FileList.Items.Clear();
        var loading = new TextBlock { Text = "读取中…", Foreground = (Brush)FindResource("MutedBrush"), FontSize = 13, Margin = new Thickness(4, 6, 0, 0) };
        FileList.Items.Add(loading);

        (List<(string Icon, string Name, string Path, bool IsDir)> rows, string? err, bool truncated) result;
        try
        {
            // 目录枚举移后台线程（大目录/网络盘不卡 UI）；只算数据，控件回 UI 线程建
            result = await System.Threading.Tasks.Task.Run(() =>
            {
                var rows = new List<(string, string, string, bool)>();
                IEnumerable<string> dEnum, fEnum;
                try
                {
                    dEnum = Directory.EnumerateDirectories(dir);
                    fEnum = Directory.EnumerateFiles(dir);
                }
                catch (Exception ex)
                {
                    return (rows, ex.Message, false);
                }
                if (keyword.Length > 0)
                {
                    dEnum = dEnum.Where(d => Path.GetFileName(d).Contains(keyword, StringComparison.OrdinalIgnoreCase));
                    fEnum = fEnum.Where(f => Path.GetFileName(f).Contains(keyword, StringComparison.OrdinalIgnoreCase));
                }

                const int cap = 2000;
                var dirList = dEnum.OrderBy(d => Path.GetFileName(d)).Take(cap + 1).ToList();
                var fileList = fEnum.OrderBy(f => Path.GetFileName(f)).Take(cap + 1).ToList();
                var truncated = dirList.Count + fileList.Count > cap;

                var dirTake = Math.Min(dirList.Count, cap);
                foreach (var d in dirList.Take(dirTake))
                    rows.Add(("📁", Path.GetFileName(d), d, true));
                var fileTake = Math.Min(fileList.Count, cap - dirTake);
                foreach (var f in fileList.Take(fileTake))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    var icon = ext switch
                    {
                        ".pdf" => "📕",
                        ".doc" or ".docx" or ".wps" => "📘",
                        ".ppt" or ".pptx" => "📙",
                        ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" => "🖼️",
                        ".txt" or ".md" => "📄",
                        _ => "📄",
                    };
                    rows.Add((icon, Path.GetFileName(f), f, false));
                }
                return (rows, (string?)null, truncated);
            });
        }
        catch (Exception ex)
        {
            if (seq != _filesRenderSeq) return;
            FileList.Items.Clear();
            FileList.Items.Add(new TextBlock { Text = $"无法读取目录：{ex.Message}", Foreground = (Brush)FindResource("DangerBrush") });
            return;
        }

        // 旧结果到达：丢弃（用户已切目录/继续输入）
        if (seq != _filesRenderSeq) return;
        FileList.Items.Clear();
        if (result.err != null)
        {
            FileList.Items.Add(new TextBlock { Text = $"无法读取目录：{result.err}", Foreground = (Brush)FindResource("DangerBrush"), TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var (icon, name, path, isDir) in result.rows)
        {
            var p = path;
            var item = isDir
                ? MakeFileItem(icon, name, () => { _currentDir = p; RenderFiles(); })
                : MakeFileItem(icon, name, () => OpenFile(p));
            FileList.Items.Add(item);
        }
        if (result.truncated)
            FileList.Items.Add(new TextBlock { Text = "… 条目过多，仅显示前 2000 项（可用搜索框过滤）", Foreground = (Brush)FindResource("MutedBrush"), FontSize = 12, Margin = new Thickness(4, 8, 0, 0) });
    }

    private FrameworkElement MakeFileItem(string icon, string name, Action open)
    {
        var btn = new WpfButton
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = icon, FontSize = 18, Margin = new Thickness(0, 0, 10, 0),
                        // 必须显式设 Foreground：TextBlock 不显式设置时取 WPF 默认系统前景（黑），
                        // 而本窗口是深色主题 → 黑色文字融进深色背景看不见（2026-09-01 用户反馈）。
                        Foreground = (Brush)FindResource("FgBrush") },
                    new TextBlock { Text = name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
                        Foreground = (Brush)FindResource("FgBrush") },
                }
            },
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 2, 0, 2),
            Padding = new Thickness(10, 8, 10, 8),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        btn.Click += (_, _) => open();
        return btn;
    }

    private void OpenFile(string path)
    {
        if (_firstRunWizardPending)
        {
            ShowBlocked("请先完成首次配置");
            return;
        }
        try
        {
            if (!UrlFilter.IsPathUnderDirectory(path, _filesRoot))
            {
                ShowBlocked("文件不在学习目录内");
                return;
            }

            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".pdf" || ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" || ext is ".txt" or ".md")
            {
                if (_web == null || _hostPanel == null) { ShowBlocked("网页组件未就绪"); return; }

                // 同文件复用已开 Tab；否则新开（多开）
                var uri = new Uri(path).AbsoluteUri;
                var existing = _web.Tabs.FirstOrDefault(t =>
                    t.Id.StartsWith("pdf-") && t.InitialUrl == uri);
                if (existing != null) { ActivateTab(existing.Id); return; }

                var id = $"pdf-{++_pdfCount}";
                var name = Path.GetFileNameWithoutExtension(path);
                RegisterAndSelect(id, name, uri);
            }
            else
            {
                ShowBlocked($"V1 内置支持 PDF/图片/TXT，暂不支持 {ext}。请先转 PDF 放入学习目录。");
            }
        }
        catch (Exception ex)
        {
            ShowBlocked($"文件预览失败：{ex.Message}");
            CrashReporter.Write(ex, "open-file");
        }
    }

    internal FrameworkElement DetachSystemControls()
    {
        _systemControls.Close();
        SystemControlsHost.Child = null;
        _systemControls.AtDock = true;
        return _systemControls.Host;
    }

    internal void RestoreSystemControls()
    {
        _systemControls.Close();
        _systemControls.AtDock = false;
        SystemControlsHost.Child = _systemControls.Host;
    }

    internal void CloseSystemControls() => _systemControls.Close();

    // ---------------- 退出验证（Step 6） ----------------

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
#if DESKTOP_ALPHA
        if (!_focus.IsActive)
        {
            Close();
            return;
        }
        var dlg = new ExitWindow(_exitPhrase, false) { Owner = this };
#else
        // 预览模式/开发模式：直接退出（给用户调整配置用，无摩擦）
        if (_options.Dev || _options.Preview)
        {
            _focus.Exit();
            Application.Current.Shutdown();
            return;
        }
        // 正式模式：独立置顶窗口验证退出语
        var cfg = AppSettings.LoadOrDefault();
        var dlg = new ExitWindow(cfg.ExitPhrase, _options.Preview || _options.Dev) { Owner = this };
#endif
        if (dlg.ShowDialog() == true)
        {
            _focus.Exit();
#if DESKTOP_ALPHA
            if (RecoveryService.WasActiveLastTime())
                MessageBox.Show("系统恢复尚未确认，请在退出后运行「恢复桌面」。", "Focus Desk Alpha");
#endif
            Application.Current.Shutdown();
        }
    }

    // ---------------- 键盘：空格计时 ----------------

#if !INTEGRATION
    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == System.Windows.Input.Key.Space && HomeView.Visibility == Visibility.Visible)
        {
            // 仅当焦点不在输入控件上时才当快捷键（避免在搜索框/退出框打空格误触）
            var focused = System.Windows.Input.FocusManager.GetFocusedElement(this) as System.Windows.DependencyObject;
            bool inInput = focused is System.Windows.Controls.TextBox or System.Windows.Controls.ComboBox;
            if (!inInput)
            {
                e.Handled = true;
                ToggleTimer();
            }
        }
        else if (e.Key == System.Windows.Input.Key.Tab
                 && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control)
        {
            // Ctrl+Tab：下一个 Tab（浏览器习惯）
            e.Handled = true;
            var order = TabOrder();
            if (order.Count > 1)
            {
                var i = order.IndexOf(_activeTab);
                var next = order[(i + 1) % order.Count];
                ActivateTab(next);
            }
        }
        else if (e.Key == System.Windows.Input.Key.D1
                 && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control)
        {
            e.Handled = true;
            var order = TabOrder();
            if (order.Count > 0) ActivateTab(order[0]);
        }
        else if (e.Key == System.Windows.Input.Key.D2
                 && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control)
        {
            e.Handled = true;
            var order = TabOrder();
            if (order.Count > 1) ActivateTab(order[1]);
        }
        else if (e.Key == System.Windows.Input.Key.R && HomeView.Visibility == Visibility.Visible
                 && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control
                 && _options.Dev)
        {
            e.Handled = true;
            ResetTimer();
        }
    }

#endif
    // ---------------- 其他 ----------------

    // 注：v0.4.x 的 SwitchMask 过渡遮罩已删（v0.5.1）：它是 WPF 层 Border，
    // 永远位于 WebView2 airspace HWND 之下，物理上盖不住网页——七方案实验已证其为死代码。

    private void ShowBlocked(string message)
    {
        BlockedText.Text = message;
        BlockedBar.Visibility = Visibility.Visible;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) => { t.Stop(); BlockedBar.Visibility = Visibility.Collapsed; };
        t.Start();
    }

    /// <summary>登录引导横幅（向导完成后由 App 层调用；原 ShowSetupHint，Public v1 起公开）。</summary>
    internal void ShowLoginHint() => ShowSetupHint();

    /// <summary>
    /// 真预览（F2）：向导「预览首页」把瞬态草稿 cfg 应用到首页可见面（专注语/快捷入口/番茄钟默认值/
    /// 文件根）。瞬态实例 Save 被抑制，预览态不落盘、返回向导后由正式提交或重启覆盖。不触碰 Tab 栏/Web 层
    /// （站点标签在向导轮本就未注册进 TabBar，提交后才按最终配置登记站点）。
    /// </summary>
    internal void ApplyConfigPreview(AppSettings cfg)
    {
        FocusQuote.Text = cfg.FocusQuote;
        _filesRoot = cfg.StudyFolder;
        _currentDir = _filesRoot;
        PomoControl.LoadConfig(cfg);
        InitSites(cfg);
#if !INTEGRATION
        BuildHomeSiteButtons();
#endif
        RenderFiles();
    }

    private void ShowSetupHint()
    {
        // 首次运行（Setup 模式，未锁定）：常驻横幅 + 开始专注按钮
        var banner = new Border
        {
            Background = (Brush)FindResource("AccentSoft"),
            BorderBrush = (Brush)FindResource("AccentBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(20, 12, 20, 12),
            Margin = new Thickness(0, 0, 0, 24),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock
        {
            Text = "首次设置：请到各标签页登录网站（登录态会保存）。准备好后 →",
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("FgBrush"),
        });
        var startBtn = new WpfButton
        {
            Content = "开始专注",
            FontSize = 14,
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(14, 0, 0, 0),
            Background = (Brush)FindResource("AccentBrush"),
            Foreground = Brushes.Black,
            FontWeight = FontWeights.Bold,
            Cursor = System.Windows.Input.Cursors.Hand,
            BorderThickness = new Thickness(0),
        };
        startBtn.Click += async (_, _) =>
        {
            try
            {
                startBtn.IsEnabled = false;
                await EnterWhenReadyAsync(_focus.EnterAsync); // Final layout before lock is complete.
                FirstRunSetup.CompleteSetup();
                banner.Visibility = Visibility.Collapsed;
                ApplyFocusModeBounds();
                ShowBlocked("已进入专注模式");
            }
            catch (Exception ex)
            {
                if (_focus.HasRecoveryResponsibility) _focus.Recover();
                ReturnToFocusDesk();
                startBtn.IsEnabled = true;
                var recoveryStatus = RecoveryService.WasActiveLastTime()
                    ? "系统恢复状态仍未确认，恢复标记已保留；Focus Desk 不会继续锁定。请先运行 --restore 并按提示恢复显示器工作区。"
                    : "系统恢复状态已确认。修正原因后可以重试。";
                MessageBox.Show($"无法进入专注模式。\n\n{recoveryStatus}\n\n{ex.Message}",
                    "Focus Desk", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        sp.Children.Add(startBtn);
        banner.Child = sp;
        // 左列 StackPanel = HomeView 里第一个 StackPanel 类型子元素（T5 背景图加入后 [0] 是 Image，
        // 不能再按下标取——按下标取会在背景图场景下静默失败 = 登录引导横幅不出现）
        if (HomeView is Grid g)
        {
            var left = g.Children.OfType<StackPanel>().FirstOrDefault();
            left?.Children.Insert(0, banner);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        App.SmokeLog("window: source initialized");
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_focus.IsExternalWindowForeground)
        {
            App.SmokeLog("window: content rendered while an approved external app is foreground; activation skipped");
            return;
        }
#if STARTUP_PROBE
        return;
#else
        // 显式夺取前台：Windows ForegroundLockTimeout 可能阻止新进程抢焦点
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        SetForegroundWindow(hwnd);
        App.SmokeLog("window: content rendered, foreground claimed");
#endif
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetDpiForWindow", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_CLOSE = 0x0010;
        if (msg == WmQueryPrepareUninstall)
        {
            handled = true;
            return _options.Preview || _firstRunWizardPending ? IntPtr.Zero : new IntPtr(1);
        }
        if (msg == WmPrepareUninstall)
        {
            handled = true;
            if (_options.Preview || _firstRunWizardPending) return IntPtr.Zero;
            try { _focus.ExitIfActive(); } catch { }
            _recoveryExitDone = true;
            Application.Current.Shutdown();
            return IntPtr.Zero;
        }
        if (msg == WM_CLOSE && _focus.IsActive)
        {
            handled = true; // 锁定期间不响应系统关闭（退出只能走软件内按钮）
        }
        return IntPtr.Zero;
    }
}
