#if INTEGRATION
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using focus_desktop.Services;
using Microsoft.Web.WebView2.Core;
using WebView = Microsoft.Web.WebView2.WinForms.WebView2;
using Image = System.Windows.Controls.Image;

namespace focus_desktop;

public partial class MainWindow
{
    private const string Origin = "https://focus-home.invalid/";
    private static readonly JsonSerializerOptions HomeJson = new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<string, string> HomeResources = typeof(MainWindow).Assembly
        .GetManifestResourceNames().Where(n => n.StartsWith("ui/", StringComparison.Ordinal))
        .ToDictionary(n => n[3..].Replace('\\', '/'));
    private readonly HomeAppearance _appearance = new();
    private readonly WindowsFormsHost _homeHost = new();
    private readonly System.Windows.Forms.Panel _homeViewport;
    private readonly TextBlock _homeStatus = new()
    {
        Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
        FontSize = 16, MaxWidth = 530, Margin = new Thickness(14)
    };
    private readonly Button _retry = new() { Content = "重新加载首页", Padding = new Thickness(18, 8, 18, 8) };
    private WebView? _homeView;
    private bool _homeReady, _closed, _goalDone, _settingsPending;
    private string _goal = "", _token = "", _failure = "";
    private long _version, _ack;
    private string HomePage => Origin + "index.html#" + _token;

    private void InitializeHome(AppSettings cfg)
    {
#if FULL_DESKTOP
        Title = "Focus Desk";
        if (!string.IsNullOrWhiteSpace(cfg.BackgroundImage))
            Loaded += async (_, _) => { await _appearance.ImportLegacyAsync(cfg.BackgroundImage); SyncHome(); };
#else
        Title = "Focus Desk · 3.0 集成预览 · 5D/E 无锁";
#endif
        StartupProbe.Prepare(this);
        WebTabService.Blocked += OnBlocked;
        _web!.Unresponsive += PromptForReload;
        _web.BrowserExited += OnBrowserExited;
        _web.RecoveryFailed += (tab, ex) =>
        {
            CrashReporter.Write(ex, "tab-recovery");
            if (_closed || tab.Id != _activeTab) return;
            tab.ContentState = WebTabService.FirstLoad.Failed;
            DisplayTab(tab);
        };
        _hostPanel = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Fill,
            BackColor = System.Drawing.Color.FromArgb(8, 28, 45) };
        WfHost.Child = _hostPanel;

        InitNavigation(OpenHomeSettings);
        PersistentHeader.Visibility = Visibility.Collapsed;
        MainLayout.RowDefinitions[0].Height = new GridLength(52);
        MainLayout.RowDefinitions.Insert(1, new RowDefinition { Height = GridLength.Auto });
        MainLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        MainLayout.ColumnDefinitions.Add(new ColumnDefinition());
        MainLayout.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 28, 45));
        var content = (Grid)HomeView.Parent;
        Grid.SetColumnSpan(_bars.Header, 2);
        Grid.SetRow(_bars.Sidebar, 1);
        Grid.SetRowSpan(_bars.Sidebar, 2);
        Grid.SetColumn(_fileStrip, 1);
        Grid.SetRow(_fileStrip, 1);
        Grid.SetRow(content, 2);
        Grid.SetColumn(content, 1);
        // The file strip belongs to the reader. Keep the hidden home browser at its
        // normal size so a reading tab cannot trigger a wallpaper resize and redraw.
        content.Children.Remove(HomeView);
        Grid.SetRow(HomeView, 1);
        Grid.SetRowSpan(HomeView, 2);
        Grid.SetColumn(HomeView, 1);
        MainLayout.Children.Add(HomeView);
        // A WPF overlay cannot cover a WebView2 child HWND. Reserve a row for notices.
        MainLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(BlockedBar, 3);
        Grid.SetColumn(BlockedBar, 1);
        BlockedBar.Margin = new Thickness(8, 4, 8, 4);
        BlockedText.TextWrapping = TextWrapping.Wrap;
        MainLayout.Children.Add(_bars.Header);
        MainLayout.Children.Add(_bars.Sidebar);
        MainLayout.Children.Add(_fileStrip);
        _softwareEntries = cfg.ExternalApps?.OrderBy(x => x.Order).ToArray() ?? [];
        _bars.SetAppIcons(_softwareEntries);
        _web.ViewCreated += TrackSiteIcon;
        _web.ViewCreated += TrackFirstLoad;
        RegisterNavigationSites();
        HomeView.Children.Clear();
        HomeView.ColumnDefinitions.Clear();
        HomeView.RowDefinitions.Clear();
        HomeView.Margin = new Thickness(0);
        _retry.Click += async (_, _) => await LoadHomeAsync();
        HomeView.Children.Add(new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { _homeStatus, _retry }
        });
        _homeViewport.ClientSizeChanged += (_, _) => FitHomeViewport();
        HomeView.Children.Add(_homeHost);
        _timer.Tick += (_, _) => SyncHome();
        _clock.Tick += (_, _) => SyncHome();
        Session.Pomodoro.Changed += SyncHome;
        Session.Pomodoro.Tick += SyncHome;
        StartupProbe.Mark("window");
        SyncHome();
    }

    private static Stream Asset(string path) =>
        typeof(MainWindow).Assembly.GetManifestResourceStream(HomeResources[path])!;

    private static BitmapImage Decode(Stream stream)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    internal static new Image Icon(string key, double size)
    {
        using var stream = Asset("assets/icons/" + key + ".png");
        return new Image { Source = Decode(stream), Width = size, Height = size };
    }

    private void Respond(CoreWebView2Environment env, CoreWebView2WebResourceRequestedEventArgs e)
    {
        string uri = e.Request.Uri;
        var path = uri.StartsWith(Origin, StringComparison.Ordinal) ? new Uri(uri).AbsolutePath[1..] : "";
        Stream? data = null;
        string mime = "";
        if (path.StartsWith("wallpaper/", StringComparison.Ordinal))
        {
            data = _appearance.OpenPhoto(uri);
            mime = _appearance.PhotoMimeType;
        }
        else if (path.StartsWith("app-icon/", StringComparison.Ordinal))
        {
            data = _bars.OpenAppIcon(Uri.UnescapeDataString(path[9..]));
            mime = "image/png";
        }
        else if (HomeResources.ContainsKey(path))
        {
            mime = Path.GetExtension(path) switch
            {
                ".html" => "text/html; charset=utf-8", ".css" => "text/css; charset=utf-8",
                ".js" => "text/javascript; charset=utf-8", ".png" => "image/png",
                ".webp" => "image/webp", _ => "application/octet-stream"
            };
            data = Asset(path);
            if (path == "index.html")
            {
                using var reader = new StreamReader(data);
                var html = reader.ReadToEnd().Replace("<body class=\"A\">", "<body class=\"A native integrated\" data-loading>")
                    .Replace("preview/mock.js", "js/home.js")
                    .Replace("<script src=\"preview/native.js\"></script>", "");
                data = new MemoryStream(Encoding.UTF8.GetBytes(html));
            }
        }
        e.Response = data == null ? env.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "") :
            env.CreateWebResourceResponse(data, 200, "OK", $"Content-Type: {mime}\r\nCache-Control: no-store\r\n" +
            "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'");
    }

    // Keep the wallpaper and browser anchored to the window. The native rail only clips the left edge.
    private void FitHomeViewport()
    {
        if (_homeView == null || _bars == null || _homeViewport.ClientSize.IsEmpty) return;
        var size = _homeViewport.ClientSize;
        int inset = (int)Math.Round(_bars.Sidebar.Width * VisualTreeHelper.GetDpi(_homeHost).DpiScaleX);
        _homeView.SetBounds(-inset, 0, size.Width + inset, size.Height);
    }

    // Start the controller on the UI thread before WPF constructs the window.
    // Keep the same native parent through attachment, including on retries.
    private sealed class HomeBrowser
    {
        public readonly WebTabService Web;
        public readonly System.Windows.Forms.Panel Viewport;
        public readonly WebView View;
        public readonly Task<CoreWebView2Environment> Ready;

        public HomeBrowser(WebTabService web, System.Windows.Forms.Panel? viewport = null)
        {
            StartupProbe.Mark("config");
            Web = web;
            var color = System.Drawing.Color.FromArgb(8, 28, 45);
            Viewport = viewport ?? new System.Windows.Forms.Panel { BackColor = color };
            View = new WebView { DefaultBackgroundColor = color, BackColor = color };
            Ready = InitializeAsync();
        }

        private async Task<CoreWebView2Environment> InitializeAsync()
        {
            Viewport.Controls.Add(View);
            Viewport.CreateControl();
            View.CreateControl();
            StartupProbe.Mark("loaded");
            var env = await Web.GetEnvironmentAsync();
            ObjectDisposedException.ThrowIf(View.IsDisposed, View);
            StartupProbe.Mark("environment");
            await View.EnsureCoreWebView2Async(env).WaitAsync(TimeSpan.FromSeconds(12));
            return env;
        }
    }

    private Task LoadHomeAsync() => AttachHomeAsync(null);

    private async Task AttachHomeAsync(HomeBrowser? home)
    {
        if (_closed) return;
        if (_homeView != null || _ready.Task.IsCompleted)
        {
            _ready.TrySetResult(false);
            _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        _homeReady = false;
        _ack = 0;
        _token = Guid.NewGuid().ToString("N");
        _failure = "";
        _retry.Visibility = Visibility.Collapsed;
        _homeStatus.Text = "正在载入桌面…";
        ReleaseHomeView();
        home ??= new HomeBrowser(_web!, _homeViewport);
        var view = home.View;
        _homeView = view;
        try
        {
            _homeHost.Visibility = Visibility.Visible;
            _homeHost.Child ??= _homeViewport;
            FitHomeViewport();
            view.KeyDown += NavigationWebKeyDown;
            await Task.Yield();
            var env = await home.Ready;
            if (_homeView != view) return;
            StartupProbe.Mark("controller");
            var core = view.CoreWebView2;
            ConfigureLocalView(core, env);
            bool navigating = false;
            core.NavigationStarting += (_, e) =>
            {
                e.Cancel = view != _homeView || e.Uri != HomePage || navigating;
                if (!e.Cancel) navigating = true;
                else if (view == _homeView && e.Uri == HomePage)
                    Dispatcher.InvokeAsync(async () => { if (view == _homeView) await LoadHomeAsync(); });
            };
            core.WebMessageReceived += (_, e) =>
            {
                if (view == _homeView && e.Source == HomePage && core.Source == HomePage)
                    ReceiveHome(view, e.WebMessageAsJson);
            };
            core.ProcessFailed += async (_, e) =>
            {
                var kind = e.ProcessFailedKind;
                await Dispatcher.Yield();
                if (view != _homeView) return;
                if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    await home.Web.HandleBrowserExitAsync(env, _hostPanel!);
                else if (kind is CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    HomeFailed("首页进程已停止响应。计时仍由本机继续。");
            };
            core.Navigate(HomePage);
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
        }
        catch (Exception ex)
        {
            if (_homeView != view) return;
            CrashReporter.Write(ex, "home-load");
            HomeFailed(ex is TimeoutException ? "首页加载超时" : ex.Message);
        }
    }

    private void ConfigureLocalView(CoreWebView2 core, CoreWebView2Environment env)
    {
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => Respond(env, e);
    }

    private void ReleaseHomeView()
    {
        var old = _homeView;
        _homeView = null;
        if (old == null) return;
        try { _homeViewport.Controls.Remove(old); }
        catch (Exception ex) { CrashReporter.Write(ex, "home-detach"); }
        try { old.Dispose(); }
        catch (Exception ex) { CrashReporter.Write(ex, "home-dispose"); }
    }

    private void CloseHome()
    {
        _closed = true;
        _homeReady = false;
        _web!.BrowserExited -= OnBrowserExited;
        _web.ViewCreated -= TrackSiteIcon;
        _web.ViewCreated -= TrackFirstLoad;
        ReleaseSoftware();
        _bars.DisposeIcons();
        _web.Unresponsive -= PromptForReload;
        Session.Pomodoro.Changed -= SyncHome;
        Session.Pomodoro.Tick -= SyncHome;
        ReleaseHomeView();
    }

    private void OnBrowserExited() => HomeFailed("浏览器进程已退出。计时仍由本机继续。");

    private void HomeFailed(string message)
    {
        if (_closed) return;
        _homeReady = false;
        _ready.TrySetResult(false);
        _homeHost.Visibility = Visibility.Collapsed;
        ReleaseHomeView();
        _failure = message;
        _homeStatus.Text = message;
        _retry.Visibility = Visibility.Visible;
        SyncHome();
    }

    private void OpenHomeSettings()
    {
#if FULL_DESKTOP
        if (_activeTab != "home" || _softwareWindows?.HasSelectedWindow == true)
        {
            ShowSettingsDialog();
            return;
        }
#else
        ActivateTab("home");
#endif
        if (_homeReady) PostHome(new { type = "settings" });
        else _settingsPending = true;
    }

    private void OnNavigationChanged() => SyncHome();

    private void PostHome(object message)
    {
        try { _homeView?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, HomeJson)); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            var stale = _homeView;
            Dispatcher.InvokeAsync(() => { if (stale != null && stale == _homeView) HomeFailed("首页连接已中断"); });
        }
    }

    private void SyncHome()
    {
        if (_closed || _bars == null) return;
        var s = Session.Snapshot();
        var p = Session.Pomodoro;
        // FocusClock already refreshes both timers on each running Pomodoro tick.
        _timer.IsEnabled = s.FreeRunning && !p.IsRunning;
        int phase = (int)s.Phase;
        int duration = (phase == 0 ? p.WorkMinutes : p.CurrentPhaseMinutes) * 60;
        int remaining = phase == 0 ? duration : (int)Math.Ceiling(s.Remaining.TotalSeconds);
        long freeSeconds = (long)s.FreeElapsed.TotalSeconds;
        var mini = phase > 0 ? $"{remaining / 60:D2}:{remaining % 60:D2}" :
            s.FreeStarted ? $"{freeSeconds / 3600:D2}:{freeSeconds / 60 % 60:D2}:{freeSeconds % 60:D2}" : "";
        RefreshNavigation(mini);
        if (_failure != "") _homeStatus.Text = _failure + (mini == "" ? "" : "\n当前计时  " + mini);
        if (_ack == 0 || _homeView == null || (_homeReady && _activeTab != "home")) return;
        PostHome(new
        {
            type = "snapshot", version = ++_version, ack = _ack,
            freeSeconds, s.FreeStarted, s.FreeRunning, phase, running = p.IsRunning,
            forced = s.ForcedWanted, locked = s.ForcedLocked, remaining, duration, work = p.WorkMinutes,
            shortBreak = p.ShortBreakMinutes, longBreak = p.LongBreakMinutes, cycles = p.CyclesUntilLong,
            round = p.CompletedCycles, quote = FocusQuote.Text, goal = _goal, done = _goalDone,
#if FULL_DESKTOP
            configureOnly = true, preparing = !_focus.IsActive,
            settings = !_homeReady ? SettingsInfo() : null,
#endif
            appearance = _appearance.Snapshot()
        });
    }

    private async void ReceiveHome(WebView view, string json)
    {
        if (_closed || view != _homeView || json.Length > 1_060_000) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("type", out var command)
                || command.ValueKind != JsonValueKind.String || !m.TryGetProperty("token", out var token)
                || token.ValueKind != JsonValueKind.String || token.GetString() != _token) return;
            var type = command.GetString();
            if (type == "wallpaper")
            {
                const string prefix = "data:image/png;base64,";
                var image = m.GetProperty("image").GetString()!;
                if (image == null || !image.StartsWith(prefix, StringComparison.Ordinal) || image.Length > 1048576) return;
                using var stream = new MemoryStream(Convert.FromBase64String(image[prefix.Length..]));
                MainLayout.Background = new ImageBrush(Decode(stream)) { Stretch = Stretch.Fill };
#if FULL_DESKTOP
                _desktopDock?.RefreshBarWallpaper();
#endif
                return;
            }
            if (json.Length > 4096 || !m.TryGetProperty("id", out var sequence)
                || sequence.ValueKind != JsonValueKind.Number || !sequence.TryGetInt64(out var id) || id <= _ack || id > int.MaxValue) return;
            if (type == "ready" && _ack == 0)
            {
                StartupProbe.Mark("ready");
                _ack = id;
                SyncHome();
                StartupProbe.Mark("snapshotSent");
                return;
            }
            if (type == "painted" && !_homeReady && _ack > 0)
            {
                _ack = id;
                _homeReady = true;
                _ready.TrySetResult(true);
                StartupProbe.Mark("painted");
                StartupProbe.Click(view, Session, this);
                _ = Dispatcher.InvokeAsync(_systemControls.RefreshLauncher, DispatcherPriority.ApplicationIdle);
                if (_settingsPending) { _settingsPending = false; PostHome(new { type = "settings" }); }
                return;
            }
            // A damaged background can fail between the initial snapshot and the first animation frame.
            if (!_homeReady && (_ack == 0 || type != "photoFailed")) return;
            if (_activeTab != "home" && type is not ("photoFailed" or "goal" or "appearance")) return;
            _ack = id;
            var p = Session.Pomodoro;
#if FULL_DESKTOP
            if (!_focus.IsActive && type?.StartsWith("pomo.", StringComparison.Ordinal) == true) return;
#endif
            switch (type)
            {
                case "free.start" when !Session.FreeRunning:
                case "free.pause" when Session.FreeRunning:
                    Session.ToggleFree();
                    break;
                case "free.reset": Session.ResetFree(); break;
                case "pomo.start" when !p.IsRunning: p.Start(); return;
                case "pomo.pause" when p.IsRunning && !p.ForcedLocked: p.Pause(); return;
                case "pomo.reset" when !p.ForcedLocked: p.Reset(); return;
                case "pomo.mode" when !p.IsRunning && m.GetProperty("minutes").GetInt32() is >= 1 and <= 180:
                    p.SetMode(m.GetProperty("minutes").GetInt32()); return;
                case "pomo.forced" when !p.ForcedLocked && m.GetProperty("enabled").GetBoolean() != p.ForcedWanted:
                    p.ToggleForcedFocus(); return;
                case "goal":
                    var goal = m.GetProperty("goal").GetString();
                    if (goal == null || goal.Length > 42 || goal.Contains('\n') || goal.Contains('\r')) return;
                    _goalDone = m.GetProperty("done").GetBoolean() && !string.IsNullOrWhiteSpace(goal);
                    _goal = goal;
                    break;
                case "appearance": _appearance.Update(m.GetProperty("appearance")); break;
                case "import":
                    await Dispatcher.Yield();
                    if (view != _homeView) return;
                    try { await _appearance.ImportAsync(this); }
                    catch (Exception ex) when (ex is InvalidDataException or FormatException or EndOfStreamException or NotSupportedException)
                    {
                        if (view == _homeView) PostHome(new { type = "error", message = ex is InvalidDataException
                            ? ex.Message : "无法读取这张照片，请换一张静态图片。" });
                        return;
                    }
                    break;
                case "remove": _appearance.Remove(); break;
                case "photoFailed": _appearance.PhotoFailed(m.GetProperty("photoUrl").GetString() ?? ""); break;
#if FULL_DESKTOP
                case "removeSoftware":
                    RemoveSoftware(m.GetProperty("entryId").GetString()!);
                    PostHome(new { type = "softwareChanged", settings = SettingsInfo() });
                    break;
#else
                case "manageSoftware":
                    await Dispatcher.Yield();
                    if (view == _homeView && _activeTab == "home" && IsEnabled) ManageSoftware();
                    break;
#endif
                case "studyFolder":
#if FULL_DESKTOP
                    PostHome(new { type = "closeSettings" });
                    ActivateTab("files");
#else
                    if (!Directory.Exists(_filesRoot)) throw new DirectoryNotFoundException("学习文件夹不可用。");
                    Process.Start(new ProcessStartInfo(_filesRoot) { UseShellExecute = true });
#endif
                    break;
                default: return;
            }
            if (view == _homeView) SyncHome();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException) { }
        catch (Exception ex)
        {
            if (view != _homeView) return;
            CrashReporter.Write(ex, "home-message");
            SyncHome();
            PostHome(new { type = "error", message = "操作失败，请检查文件格式和目录权限后重试。" });
        }
    }
}
#endif
