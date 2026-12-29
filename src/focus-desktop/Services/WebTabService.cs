using System.IO;
using Microsoft.Web.WebView2.Core;

using WebView = Microsoft.Web.WebView2.WinForms.WebView2;
using Failure = Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind;

namespace focus_desktop.Services;

/// <summary>
/// WebView2 Tab 管理：
/// - 单 Environment + 固定 UserDataFolder（exe 旁 focus-desktop-data/WebViewProfile）
///   → 所有 Tab 共享登录态，重启保持（spec §9）
/// - 每个 Tab 一个 WebView2 控件，按需创建，激活时置顶
/// - NavigationStarting 顶层白名单；NewWindowRequested 转内部 Tab；DownloadStarting 取消
/// - 懒加载：RegisterTab 只登记元数据，EnsureTabAsync 首次激活才建控件
/// - ProcessFailed 自愈：渲染进程崩溃 → 自动重建该 Tab；浏览器进程崩溃 → 重建环境，后台页按需恢复
/// </summary>
public sealed class WebTabService : IDisposable
{
    private CoreWebView2Environment? _env;
    private Task? _environmentCreation;
    private int _environmentGeneration;

    private readonly List<TabInfo> _tabs = new();
    private readonly string _profileDir;

#if INTEGRATION
    internal enum FirstLoad { Loading, Slow, Ready, Failed }
#endif

    /// <summary>Tab 元数据（懒加载：View 可能为 null 直到 EnsureTabAsync）。</summary>
    public sealed class TabInfo(string id, string title, string initialUrl)
    {
        public string Id { get; } = id;
        public string Title { get; } = title;
        public string InitialUrl { get; } = initialUrl;
        public WebView? View { get; internal set; }
        internal WebView? PendingView;
        internal TaskCompletionSource<TabInfo>? Creation;
        internal string? ResumeUrl;
        internal string? OpenAddress;
        internal bool ReturnedToEntry;
#if INTEGRATION
        internal ulong? FirstNavigation;
        internal FirstLoad ContentState;
#endif
    }

    private TabInfo? _active;
    private bool _disposed;

    /// <summary>懒加载注册（不建控件）；返回可立即显示的 Tab。</summary>
    public TabInfo RegisterTab(string id, string title, string initialUrl)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_tabs.Any(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"tab {id} 已存在");
        var info = new TabInfo(id, title, initialUrl);
        _tabs.Add(info);
        return info;
    }

#if FULL_DESKTOP
    internal AppSettings? FrozenSettings { get; set; }

    internal void MoveTab(TabInfo source, TabInfo target)
    {
        var index = _tabs.IndexOf(target);
        _tabs.Remove(source);
        _tabs.Insert(index, source);
    }
#endif

    public WebTabService()
    {
        _profileDir = Path.Combine(Paths.DataDir, "WebViewProfile");
        Directory.CreateDirectory(_profileDir);
    }

    public IReadOnlyList<TabInfo> Tabs => _tabs;
#if INTEGRATION
    internal event Action<TabInfo>? ViewCreated;
#endif

    private static bool IsLocalText(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile
        && Path.GetExtension(uri.LocalPath).ToLowerInvariant() is ".txt" or ".md";

    /// <summary>WebView2 Runtime 缺失时抛带安装指引的异常（UI 层转友好卡片）。</summary>
    public Task EnsureEnvironmentAsync() => GetEnvironmentAsync();

    internal void BeginEnvironmentCreation()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_env == null) _environmentCreation ??= CreateEnvironmentAsync(++_environmentGeneration);
    }

    internal async Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        BeginEnvironmentCreation();
        if (_env != null) return _env;
        var creation = _environmentCreation!;
        try { await creation.WaitAsync(TimeSpan.FromSeconds(12)); }
        finally
        {
            if (creation == _environmentCreation)
            {
                // WebView2 创建不可取消。重试时隔离超时后迟到的旧环境。
                if (!creation.IsCompleted) ++_environmentGeneration;
                _environmentCreation = null;
            }
        }
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _env ?? throw new InvalidOperationException("浏览器环境已失效，请重试。");
    }

    private async Task CreateEnvironmentAsync(int generation)
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _profileDir, null);
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (generation == _environmentGeneration) _env = env;
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            throw new InvalidOperationException(
                "未检测到 WebView2 运行时（Edge 内核）。请安装：https://developer.microsoft.com/microsoft-edge/webview2/", ex);
        }
    }

    // UI 线程上按注册实例共享任务。同 ID 重开会得到独立实例，旧回调不能写回新标签。
    public Task<TabInfo> EnsureTabAsync(string id, System.Windows.Forms.Control host)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var info = _tabs.FirstOrDefault(t => t.Id == id)
            ?? throw new KeyNotFoundException($"tab {id} 未注册");
        if (info.View != null) return Task.FromResult(info);
        if (info.Creation != null) return info.Creation.Task;

        var creation = new TaskCompletionSource<TabInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        info.Creation = creation;
        _ = CreateAsync(info, host, creation);
        return creation.Task;
    }

    private async Task CreateAsync(TabInfo info, System.Windows.Forms.Control host, TaskCompletionSource<TabInfo> creation)
    {
        WebView? view = null;
        try
        {
            var env = await GetEnvironmentAsync();
            if (info.Creation != creation) return;
            view = new WebView
            {
#if INTEGRATION
                Size = host.ClientSize,
#else
                Dock = DockStyle.Fill,
#endif
                // 加载期间底色=主题深灰（默认白会在暗色站点上闪白屏——录屏确认的白屏就是它）
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x23, 0x26, 0x2C),
                // 控件初始化前的 WinForms 底色也压成深灰：CoreWebView2 就绪前控件画的是
                // BackColor（默认 SystemColors.Control=#F0F0F0）——2026-08-31 视频里
                // PDF 首开 0.75s 纯白闪即此来源（创建期控件尚未初始化时的裸底色）
                BackColor = System.Drawing.Color.FromArgb(0x23, 0x26, 0x2C),
                // 入宿主前保持隐藏，只有 Activate 能显示控件。
                Visible = false,
            };
            info.PendingView = view;
            host.Controls.Add(view);
            if (IsLocalText(info.InitialUrl)) view.DefaultBackgroundColor = System.Drawing.Color.White;
            await view.EnsureCoreWebView2Async(env).WaitAsync(TimeSpan.FromSeconds(12));
            if (info.PendingView != view) return;
            view.CoreWebView2.NavigationCompleted += async (_, e) =>
            {
                if (info.View != view || !e.IsSuccess || !IsLocalText(view.CoreWebView2.Source)) return;
                try
                {
                    // Local text inherits browser theme and has no page background of its own.
                    await view.CoreWebView2.ExecuteScriptAsync("""
                        for (const element of [document.documentElement, document.body, document.querySelector('pre.plain')]) {
                            if (!element) continue;
                            element.style.setProperty('color-scheme', 'light', 'important');
                            element.style.setProperty('background-color', '#ffffff', 'important');
                            element.style.setProperty('color', '#202124', 'important');
                        }
                        """);
                }
                catch (Exception ex) { CrashReporter.Write(ex, "text-preview-style"); }
            };

#if FULL_DESKTOP
            var cfg = FrozenSettings ?? throw new InvalidOperationException("站点配置尚未就绪。");
#else
            var cfg = AppSettings.LoadOrDefault();
            // 站点 preset 的域名真相在 SiteCatalog。这里不能只信 config 中旧的
            // whitelist，否则升级后新增/迁移的域名（如 notebook.google.com）
            // 会在真正的 WebView 导航策略层仍被拦截。
            SiteCatalog.ComputeEffectiveDomains(cfg, out var effectiveWhitelist, out var effectiveLoginDomains);
            cfg.Whitelist = effectiveWhitelist;
            cfg.LoginDomains = effectiveLoginDomains;
#endif
            WirePolicy(view, cfg);
            TrackResumeAddress(info, view, cfg);
            WireTextPreview(view, cfg, env);
            WireTitleSync(info, view);
            view.CoreWebView2.ProcessFailed += async (_, e) =>
            {
                try { await HandleFailureAsync(info, view, host, e.ProcessFailedKind); }
                catch (Exception ex) { CrashReporter.Write(ex, "tab-process-failed"); }
            };

            var address = info.OpenAddress = ResumeAddress(info, cfg);
            if (!string.IsNullOrEmpty(address))
                view.CoreWebView2.Navigate(address);
            if (info.PendingView != view) return;
            info.View = view;
#if INTEGRATION
            try { ViewCreated?.Invoke(info); }
            catch (Exception ex) { CrashReporter.Write(ex, "tab-icon"); }
#endif
            creation.TrySetResult(info);
        }
        catch (Exception ex)
        {
            if (info.Creation == creation && info.PendingView == view) creation.TrySetException(ex);
        }
        finally
        {
            if (info.Creation == creation && info.PendingView == view)
            {
                info.PendingView = null;
                info.Creation = null;
                if (info.View == null) Release(view);
            }
        }
    }

    private static string ResumeAddress(TabInfo info, AppSettings cfg)
    {
        if (info.ResumeUrl != null && CanResume(info.InitialUrl, info.ResumeUrl, cfg))
            return info.ResumeUrl;
        if (info.ResumeUrl != null) info.ReturnedToEntry = true;
        return info.InitialUrl;
    }

    internal static bool CanResume(string initial, string source, AppSettings cfg)
    {
        if (!Uri.TryCreate(initial, UriKind.Absolute, out var start)
            || !Uri.TryCreate(source, UriKind.Absolute, out var uri)
            || uri.Scheme != start.Scheme || uri.Authority != start.Authority
            || uri.UserInfo.Length != 0 || !UrlFilter.IsAllowed(uri, cfg)) return false;
        if (uri.IsFile) return File.Exists(uri.LocalPath);
        if (cfg.LoginDomains.Any(d => uri.Host == d || uri.Host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)))
            return false;
        var path = Uri.UnescapeDataString(uri.AbsolutePath).ToLowerInvariant();
        return !new[] { "login", "logout", "signin", "sign-in", "auth", "callback", "token", "reset", "verify", "magic-link", "sso", "activate" }
            .Any(path.Contains) && uri.Query.Length == 0 && uri.Fragment.Length == 0;
    }

    private static void TrackResumeAddress(TabInfo info, WebView view, AppSettings cfg)
    {
        var core = view.CoreWebView2;
        ulong current = 0;
        string? pending = null;
        bool isGet = false;
        core.AddWebResourceRequestedFilter("http://*", CoreWebView2WebResourceContext.Document);
        core.AddWebResourceRequestedFilter("https://*", CoreWebView2WebResourceContext.Document);
        core.NavigationStarting += (_, e) =>
        {
            if (e.Cancel) return;
            current = e.NavigationId;
            pending = e.IsRedirected ? null : e.Uri;
            isGet = false;
        };
        core.WebResourceRequested += (_, e) =>
        {
            if (e.ResourceContext == CoreWebView2WebResourceContext.Document && e.Request.Uri == pending)
            {
                isGet = e.Request.Method == "GET";
                pending = null;
            }
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (info.View != view || !e.IsSuccess || e.NavigationId != current || e.HttpStatusCode >= 400) return;
            var source = core.Source;
            var safe = (isGet || source.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                && CanResume(info.InitialUrl, source, cfg);
            info.ResumeUrl = safe ? source : null;
            info.ReturnedToEntry = !safe && source != info.InitialUrl;
        };
    }

    private static void Release(WebView? view)
    {
        try { view?.Dispose(); }
        catch (Exception ex) { CrashReporter.Write(ex, "tab-dispose"); }
    }

    public bool CloseTab(string id)
    {
        var info = _tabs.FirstOrDefault(t => t.Id == id);
        if (info == null) return false;
        _tabs.Remove(info);
        if (_active == info) _active = null;
        info.Creation?.TrySetCanceled();
        info.Creation = null;
        ResetView(info);
        return true;
    }

    private static void ResetView(TabInfo info)
    {
        var view = info.View ?? info.PendingView;
        info.View = info.PendingView = null;
        Release(view);
    }

    public async Task<bool> RecreateTabAsync(string id, System.Windows.Forms.Control host)
    {
        var info = _tabs.FirstOrDefault(t => t.Id == id);
        if (info == null) return false;
        if (info.View != null) ResetView(info);
        await EnsureTabAsync(id, host);
        if (_active == info) Activate(id);
        return true;
    }

    private async Task HandleFailureAsync(TabInfo info, WebView view, System.Windows.Forms.Control host, Failure kind)
    {
        // 先退出 WebView2 回调再释放控件或弹窗。旧控件的重复通知会在这里被过滤。
        await Task.Yield();
        if (info.View != view || _disposed) return;
        ProcessFailed?.Invoke(kind);
        if (kind == Failure.RenderProcessUnresponsive)
        {
            Unresponsive?.Invoke(info);
            return;
        }
        if (kind is not (Failure.RenderProcessExited or Failure.BrowserProcessExited)) return;

        if (kind == Failure.BrowserProcessExited)
        {
            if (_env != null) await HandleBrowserExitAsync(_env, host);
            return;
        }
        await RecoverAsync([info], host, kind);
    }

    internal event Action? BrowserExited;

    internal Task HandleBrowserExitAsync(CoreWebView2Environment failed, System.Windows.Forms.Control host)
    {
        if (_disposed || _env != failed) return Task.CompletedTask;
        _env = null;
        _environmentCreation = null;
        BrowserExited?.Invoke();
        var affected = _tabs.Where(t => t.View != null || t.PendingView != null)
            .OrderByDescending(t => t == _active).ToArray();
        return RecoverAsync(affected, host, Failure.BrowserProcessExited);
    }

    private async Task RecoverAsync(TabInfo[] affected, System.Windows.Forms.Control host, Failure kind)
    {
        foreach (var tab in affected) ResetView(tab);
        // 浏览器退出后仅恢复当前页和用户已发起的创建请求，其余保留元数据。
        foreach (var tab in affected)
        {
            if (!_tabs.Contains(tab)) continue;
            if (kind == Failure.BrowserProcessExited && tab != _active && tab.Creation == null) continue;
            try
            {
                if (tab.Creation != null && tab.PendingView == null)
                    _ = CreateAsync(tab, host, tab.Creation);
                await EnsureTabAsync(tab.Id, host);
                if (_active == tab) Activate(tab.Id);
            }
            catch (OperationCanceledException) when (!_tabs.Contains(tab)) { }
            catch (Exception ex) { RecoveryFailed?.Invoke(tab, ex); }
        }
    }

    public static event Action<Failure>? ProcessFailed;
    public event Action<TabInfo>? Unresponsive;
    public event Action<TabInfo, Exception>? RecoveryFailed;

    private static void WireTextPreview(WebView view, AppSettings cfg, CoreWebView2Environment env)
    {
        var core = view.CoreWebView2;
        CancellationTokenSource? preview = null;
        view.Disposed += (_, _) => preview?.Cancel();
        core.NavigationStarting += (_, e) => { if (!e.Cancel) preview?.Cancel(); };
        core.AddWebResourceRequestedFilter("file://*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += async (_, e) =>
        {
            if (!IsLocalText(e.Request.Uri)) return;
            var uri = new Uri(e.Request.Uri);
            using var deferral = e.GetDeferral();
            preview?.Cancel();
            using var request = preview = new CancellationTokenSource();
            var token = request.Token;
            try
            {
                var bytes = await Task.Run(() =>
                {
                    string html;
                    try { html = TextPreview.Render(uri.LocalPath, cfg.StudyFolder, uri.Query == "?full=1", token); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { html = TextPreview.Error(ex); }
                    token.ThrowIfCancellationRequested();
                    return System.Text.Encoding.UTF8.GetBytes(html);
                }, token);
                if (view.IsDisposed || token.IsCancellationRequested) return;
                e.Response = env.CreateWebResourceResponse(
                    new MemoryStream(bytes), 200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { CrashReporter.Write(ex, "text-preview-response"); }
            finally { if (preview == request) preview = null; }
        };
    }

    private static void WirePolicy(Microsoft.Web.WebView2.WinForms.WebView2 view, AppSettings cfg)
    {
        var core = view.CoreWebView2;

        // 1) 顶层导航白名单
        core.NavigationStarting += (s, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && !UrlFilter.IsAllowed(uri, cfg))
            {
                e.Cancel = true;
                Blocked?.Invoke(uri.Host);
            }
        };

        // 2) 新窗口一律转内部导航（同 Tab 内打开，不开系统浏览器）
        core.NewWindowRequested += (s, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && UrlFilter.IsAllowed(uri, cfg))
            {
                e.Handled = true;
                core.Navigate(uri.ToString());
            }
            else
            {
                e.Handled = true;
                Blocked?.Invoke(uri?.Host ?? "unknown");
            }
        };

        // 3) 下载默认取消（V1 简单策略；学习场景文件都在本地学习目录）
        core.DownloadStarting += (s, e) =>
        {
            e.Cancel = true;
        };
    }

    private static void WireTitleSync(TabInfo info, WebView view)
    {
        // v0.4.3（用户 2026-08-31 指示）：Tab 只显示站点短名（学习文件/哔哩哔哩/Chat GPT/
        // DeepSeek/AI Studio），不拼页面标题——拼标题会把 Tab 横向拖长（B站标题特长）。
        // 页面标题变化不再反映到 Tab 文字；仍订阅事件，保证短名在标题抖动下稳定。
        view.CoreWebView2.DocumentTitleChanged += (s, e) =>
        {
            if (info.View == view) TitleChanged?.Invoke(info.Id, info.Title);
        };
    }

    public static event Action<string>? Blocked;
    public static event Action<string, string>? TitleChanged;

    /// <summary>
    /// Tab 切换（v0.4.2 定稿：网页间「全员常显 + WinForms z 序」，像素实测验证）。
    ///
    /// 根因（2026-08-31 像素级取证，50ms 粒度逐帧）：
    /// Visible=false 隐藏 WebView2 → Chromium 挂起并丢弃合成表面；
    /// Visible=true 恢复时重建表面，期间露出窗口底色——切换后 50~250ms 纯白闪(#F0F0F0)，
    /// 且被挂起的站点 Resume 后常不能及时重绘（chatgpt→bili 800ms 仍黑屏）。
    /// 旧版靠 WPF 层 SwitchMask 遮罩盖白闪——但 WebView2 是 airspace HWND 凌驾于整个
    /// WPF 层之上，遮罩永远压在网页下面，物理上盖不住（白闪帧里无任何遮罩色）。
    ///
    /// 本方案：网页互切时所有 WebView 恒 Visible=true（合成表面常驻、渲染进程不挂起，
    /// 等同浏览器后台标签），切换仅 Control.BringToFront() 改 WinForms 同层 z 序——
    /// 不动窗口显示状态 = 无重建 = 瞬时。实测：切换 50ms 内画面即为目标页、零白闪；
    /// 被遮挡的页面保留画面，B站视频切走不中断。
    /// 注意：BringToFront 是 WinForms 层调用（子 HWND 在宿主面板兄弟链内排序），
    /// 与曾用 Win32 SetWindowPos(HWND_TOP) 提顶不同——后者会越出宿主层级盖住 WPF 顶栏
    /// （2026-08-31 上午 z 序方案三连败的根源），勿混淆回退。
    ///
    /// 完整实验档案（七个被否决方案 + 取证方法）见 windows-desktop-app skill：
    /// references/webview2-tab-switching.md
    /// </summary>
    /// <summary>网页互切后触发（参数 false=已就绪页秒切），创建期切换触发 true
    /// （首开站/PDF 的等待反馈）。v0.5.1：WPF 遮罩已删（airspace 之下无效），保留事件签名，
    /// 让 UI 层将来可挂进度指示等真正画得上去的反馈层。</summary>
    public static event Action<bool>? Switched;

    /// <summary>
    /// Tab 切换（v0.5.1：网页间「全员常显 + WinForms z 序」；非网页目标不再冻结 WebView）。
    ///
    /// 两处关键修正（2026-08-31 视频逐帧取证定罪）：
    /// ① 目标为首页/文件时旧版把所有 WebView Visible=false —— 重新触发 Chromium 挂起 +
    ///    丢合成表面，经文件页中转回网页时必白闪（视频中 6.5s 切回 B 站白闪实锤）。
    ///    现改为一律不动可见性：WebView 恒 visible，切到首页/文件时由不透明 WPF 视图盖住
    ///    （等同浏览器后台标签，官方支持：visible 被遮挡的 WebView 继续渲染不挂起）。
    /// ② Switched 事件带「是否创建期」参数：仅创建期切换（首开站/PDF，用户需等待反馈）
    ///    才闪遮罩；z 序秒切不闪（此前每次切换都闪，首开时黑白翻转纯粹添乱）。
    ///
    /// 原方案（网页互切）不变：所有 WebView 恒 Visible=true（合成表面常驻、渲染进程不挂起），
    /// 切换仅 Control.BringToFront() 改 WinForms 同层 z 序——不动窗口显示状态 = 无重建 = 瞬时。
    /// </summary>
    public void Activate(string? id)
    {
        var target = id == null ? null : _tabs.FirstOrDefault(t => t.Id == id);
        _active = target;
        if (target?.View != null)
        {
#if INTEGRATION
            // WPF has not arranged the incoming file strip yet. Fitting now would
            // resize the target to the outgoing page's height and back again.
            if (target.View.Size != target.View.Parent?.ClientSize)
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(FitActiveView,
                    System.Windows.Threading.DispatcherPriority.Loaded);
#endif
            if (!target.View.Visible)
            {
                try { target.View.CoreWebView2.Resume(); } catch { }
                target.View.Visible = true;
            }
            target.View.BringToFront();
        }
        // else：目标为首页/文件（非网页）——一律不动 WebView 可见性（见上①）
        Switched?.Invoke(target != null && target.View == null); // 仅创建期=true
    }

#if INTEGRATION
    // Keep background web surfaces alive without resizing all of them when the file strip opens.
    internal void FitActiveView()
    {
        if (_active?.View is { IsDisposed: false, Parent: { } host } view && !host.ClientSize.IsEmpty)
            view.Size = host.ClientSize;
    }
#endif

    public void Dispose()
    {
        _disposed = true;
        foreach (var tab in _tabs.ToArray()) CloseTab(tab.Id);
    }
}
