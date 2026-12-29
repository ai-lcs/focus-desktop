#if INTEGRATION
using System.Diagnostics;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using focus_desktop.Services;

namespace focus_desktop;

public partial class MainWindow
{
    private IReadOnlyList<ExternalAppEntry> _softwareEntries = [];
    private ExternalAppWindowService? _softwareWindows;
    private string _activeSoftware = "";
    private readonly TextBlock _softwareNotice = new()
    {
        Visibility = Visibility.Collapsed, Padding = new Thickness(4, 6, 4, 6),
        FontSize = 12, TextAlignment = TextAlignment.Center, MaxHeight = 104,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(12, 47, 63)),
        Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap
    };

    private void TrackSiteIcon(WebTabService.TabInfo tab)
    {
        if (_siteTabs.TryGetValue(tab.Id, out var site) && tab.View != null)
            _bars.TrackSiteIcon(tab.Id, site.Url, tab.View);
    }

#if FULL_DESKTOP
    private AppSettings LoadNavigationSettings()
    {
        var current = AppSettings.LoadOrDefault(out var status);
        if (status != AppSettings.ConfigLoadStatus.Valid || current.ExternalApps == null ||
            JsonSerializer.Serialize(current.ExternalApps.OrderBy(e => e.Order)) != JsonSerializer.Serialize(_softwareEntries))
            throw new InvalidOperationException("软件名单已变化，请退出后检查完整设置。");

        return current;
    }

    internal void RemoveSoftware(string id)
    {
        var entry = _softwareEntries.SingleOrDefault(e => e.Id == id)
            ?? throw new InvalidOperationException("软件不在当前名单中。");
        var current = LoadNavigationSettings();
        // Only subtract from the frozen list. Never accept launch details from a web message.
        var remaining = _softwareEntries.Where(e => e != entry).ToList();
        current.ExternalApps = remaining;
        current.Save();
        _softwareEntries = remaining;
        _focus.RefreshDockSettings(remaining);
        var removedActive = _softwareWindows?.RemoveEntry(id) == true;
        if (removedActive) _activeSoftware = "";
        SetSoftwareNotice("");
        _bars.SetAppIcons(remaining);
        DrawNavigation();
        if (removedActive) ReturnToFocusDesk();
    }

    internal void AttachDesktopSoftware(ExternalAppWindowService windows)
    {
        _softwareWindows = windows;
        windows.ForegroundChanged += OnSoftwareForegroundChanged;
        windows.WindowReady += PrepareForExternalWindow;
        SetSoftwareNotice("");
    }

    internal void DetachDesktopSoftware(ExternalAppWindowService windows)
    {
        if (!ReferenceEquals(_softwareWindows, windows)) return;
        ReleaseSoftware();
        SetSoftwareNotice("");
        if (!_closed) DrawNavigation();
    }
#else
    private void ManageSoftware()
    {
        var settings = AppSettings.LoadOrDefault(out var status);
        if (status != AppSettings.ConfigLoadStatus.Valid || !settings.IsConfigured())
        {
            PostHome(new { type = "error", message = "无法读取软件名单，原配置已保留。请检查预览配置。" });
            return;
        }
        var dialog = new SoftwareManagerWindow(settings) { Owner = this };
        if (dialog.ShowDialog() == true && !_closed)
        {
            UpdateSoftware(dialog.Entries);
            PostHome(new { type = "softwareSaved" });
        }
    }

    private void UpdateSoftware(IReadOnlyList<ExternalAppEntry> entries)
    {
        _softwareEntries = entries.OrderBy(x => x.Order).ToArray();
        if (entries.Count == 0) ReleaseSoftware();
        else _softwareWindows?.UpdatePreviewEntries(_softwareEntries);
        _activeSoftware = "";
        SetSoftwareNotice("");
        _bars.SetAppIcons(_softwareEntries);
        DrawNavigation();
    }
#endif

    private void ReleaseSoftware()
    {
        if (_softwareWindows == null) return;
        _softwareWindows.ForegroundChanged -= OnSoftwareForegroundChanged;
#if FULL_DESKTOP
        _softwareWindows.WindowReady -= PrepareForExternalWindow;
        _softwareWindows.CancelRequests();
#else
        _softwareWindows.Dispose();
#endif
        _softwareWindows = null;
        _activeSoftware = "";
    }

    private void OnSoftwareForegroundChanged() => Dispatcher.InvokeAsync(RefreshSoftwareForeground);

    private void RefreshSoftwareForeground()
    {
        if (_closed || _softwareWindows == null) return;
#if FULL_DESKTOP
        if (!_focus.IsActive) return;
#endif
        var current = _softwareWindows.ForegroundEntryId ?? "";
        if (current == _activeSoftware) return;
#if FULL_DESKTOP
        // The bars can take focus between mouse-down and the actual navigation action.
        if (current == "" && Application.Current.Windows.OfType<Window>()
            .Any(window => window.IsActive && (window is TopBarWindow or DockWindow || (_desktopDock != null && window.Owner == _desktopDock)))) return;
#endif
        _activeSoftware = current;
        if (current != "") SetSoftwareNotice("");
        DrawNavigation();
        OnNavigationChanged();
    }

    private void SetSoftwareNotice(string text)
    {
        if (_softwareNotice.Text == text) return;
        _softwareNotice.ToolTip = text;
        _softwareNotice.Text = text;
        _softwareNotice.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private long _switchRequest;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private async Task<bool> ActivateWorkspaceAsync()
    {
        var request = ++_switchRequest;
        var watch = Stopwatch.StartNew();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || _closed) return false;
        if (GetForegroundWindow() != hwnd) Activate();
        if (GetForegroundWindow() != hwnd) SetForegroundWindow(hwnd);

        // Let the navigation click finish before restoring input to the selected page.
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        for (var i = 0; i <= 12; i++)
        {
            if (_closed || request != _switchRequest) return false;
            var foreground = GetForegroundWindow();
            var main = foreground == hwnd && WindowState != WindowState.Minimized;
            if (main || OwnedWindows.OfType<Window>().Any(w => w.IsActive &&
                new WindowInteropHelper(w).Handle == foreground))
            {
                RefreshSoftwareForeground();
                if (main && IsEnabled && _siteMenu?.IsOpen != true)
                {
                    var page = _activeTab == "home" ? _homeView :
                        NavigationTabs.FirstOrDefault(t => t.Id == _activeTab)?.View;
                    if (page is { IsDisposed: false, Visible: true, CanFocus: true, ContainsFocus: false }) page.Focus();
                }
                App.SmokeLog($"switch back: {(main ? "page" : "dialog")} {watch.ElapsedMilliseconds}ms");
                return true;
            }
            if (i < 12) await Task.Delay(25);
        }
        RefreshSoftwareForeground();
        App.SmokeLog($"switch back: foreground unconfirmed {watch.ElapsedMilliseconds}ms");
        SetSoftwareNotice("未能确认 Focus Desk 已回到前台，请再次点击目标页面。");
        return false;
    }

    private async Task ActivateSoftwareAsync(string id)
    {
        var entry = _softwareEntries.FirstOrDefault(e => e.Id == id);
        if (_closed || entry == null) return;
        var request = ++_switchRequest;
        var watch = Stopwatch.StartNew();
        try
        {
#if FULL_DESKTOP
            if (!_focus.IsActive || _softwareWindows == null)
            {
                SetSoftwareNotice("进入专注模式后才能打开外部软件。");
                return;
            }
#else
            if (_softwareWindows == null)
            {
                // 无锁预览只监听窗口事件，不设置工作区或安装键盘钩子。
                _softwareWindows = new ExternalAppWindowService(_softwareEntries, null);
                _softwareWindows.ForegroundChanged += OnSoftwareForegroundChanged;
            }
#endif
            var windows = _softwareWindows;
            var intent = windows.BeginIntent(id);
            SetSoftwareNotice("");
            var activation = windows.ActivateAsync(entry, intent);
            if (await Task.WhenAny(activation, Task.Delay(450)) != activation && windows.IsCurrentIntent(intent))
                SetSoftwareNotice($"正在打开\n{entry.DisplayName}…");
            var result = await activation;
            if (request != _switchRequest || !windows.IsCurrentIntent(intent) || result.Superseded) return;
            var status = result.Activated ? "confirmed" : result.LaunchPending ? "pending" : result.Error;
            App.SmokeLog($"switch out: {status} {watch.ElapsedMilliseconds}ms");
#if FULL_DESKTOP
            if (!_focus.IsActive) return;
            if (!result.Activated && !result.LaunchPending)
            {
                ReturnToFocusDesk();
            }
#endif
            RefreshSoftwareForeground();
            if (result.Activated) SetSoftwareNotice("");
#if FULL_DESKTOP
            else if (result.LaunchPending) SetSoftwareNotice($"{entry.DisplayName} 尚未显示窗口，稍后可再次点击侧栏入口。");
#else
            else if (result.LaunchPending) SetSoftwareNotice($"{entry.DisplayName} 仍在启动，请稍候或从任务栏切换。");
#endif
            else SetSoftwareNotice($"{entry.DisplayName} · {result.Error}");
        }
        catch (Exception ex)
        {
            CrashReporter.Write(ex, "software-switch");
            if (request != _switchRequest) return;
#if FULL_DESKTOP
            if (_closed || !_focus.IsActive) return;
            ReturnToFocusDesk();
            SetSoftwareNotice($"无法打开 {entry.DisplayName}，请退出后通过「Focus Desk 设置」检查软件入口。");
#else
            if (!_closed) SetSoftwareNotice($"无法打开 {entry.DisplayName}，请在设置中检查软件入口。");
#endif
        }
    }
}
#endif
