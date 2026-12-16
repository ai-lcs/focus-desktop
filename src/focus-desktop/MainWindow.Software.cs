#if INTEGRATION
using System.Windows;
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
        Visibility = Visibility.Collapsed, Padding = new Thickness(14, 6, 14, 6),
        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(12, 47, 63)),
        Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap
    };

    private void LoadNavigationIcons()
    {
        if (_closed) return;
        _bars.SetAppIcons(_softwareEntries);
        foreach (var (id, site) in _siteTabs) _bars.LoadSiteIcon(id, site.Url);
        DrawNavigation();
    }

    private void TrackSiteIcon(WebTabService.TabInfo tab)
    {
        if (_siteTabs.TryGetValue(tab.Id, out var site) && tab.View != null)
            _bars.TrackSiteIcon(tab.Id, site.Url, tab.View);
    }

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
        if (entries.Count > 0) _railVisible = true;
        SetSoftwareNotice("");
        _bars.SetAppIcons(_softwareEntries);
        DrawNavigation();
    }

    private void ReleaseSoftware()
    {
        if (_softwareWindows == null) return;
        _softwareWindows.ForegroundChanged -= OnSoftwareForegroundChanged;
        _softwareWindows.Dispose();
        _softwareWindows = null;
        _activeSoftware = "";
    }

    private void OnSoftwareForegroundChanged() => Dispatcher.InvokeAsync(RefreshSoftwareForeground);

    private void RefreshSoftwareForeground()
    {
        if (_closed || _softwareWindows == null) return;
        var current = _softwareWindows.ForegroundEntryId ?? "";
        if (current == _activeSoftware) return;
        _activeSoftware = current;
        if (current != "") SetSoftwareNotice("");
        DrawNavigation();
    }

    private void SetSoftwareNotice(string text)
    {
        _softwareNotice.Text = text;
        _softwareNotice.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task ActivateSoftwareAsync(string id)
    {
        var entry = _softwareEntries.FirstOrDefault(e => e.Id == id);
        if (_closed || entry == null) return;
        try
        {
            if (_softwareWindows == null)
            {
                // 无锁预览只监听窗口事件，不设置工作区或安装键盘钩子。
                _softwareWindows = new ExternalAppWindowService(_softwareEntries, null);
                _softwareWindows.ForegroundChanged += OnSoftwareForegroundChanged;
            }
            var windows = _softwareWindows;
            var intent = windows.BeginIntent(id);
            SetSoftwareNotice("");
            var activation = windows.ActivateAsync(entry, intent);
            if (await Task.WhenAny(activation, Task.Delay(450)) != activation && windows.IsCurrentIntent(intent)
                && _activeSoftware != id)
                SetSoftwareNotice($"正在打开 {entry.DisplayName}…");
            var result = await activation;
            if (!windows.IsCurrentIntent(intent) || result.Superseded) return;
            RefreshSoftwareForeground();
            if (result.Activated) SetSoftwareNotice("");
            else if (result.LaunchPending) SetSoftwareNotice($"{entry.DisplayName} 仍在启动，请稍候或从任务栏切换。");
            else SetSoftwareNotice($"{entry.DisplayName} · {result.Error}");
        }
        catch (Exception ex)
        {
            CrashReporter.Write(ex, "software-switch");
            if (!_closed) SetSoftwareNotice($"无法打开 {entry.DisplayName}，请在设置中检查软件入口。");
        }
    }
}
#endif
