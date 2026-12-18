#if FULL_DESKTOP
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using focus_desktop.Services;
using Color = System.Windows.Media.Color;

namespace focus_desktop;

public partial class MainWindow
{
    private readonly string _exitPhrase;
    private readonly Stopwatch _focused = new();
    internal FocusSession CurrentSession => Session;
    internal TimeSpan FocusElapsed => _focused.Elapsed;
    internal bool CanEnterDesktop => !_closed && IsVisible && WindowState != WindowState.Minimized
        && _homeReady && _bars.ExitReady;

    internal async Task PrepareDesktopAsync(bool automatic)
    {
        var label = new TextBlock
        {
            Text = !automatic && RecoveryService.RequiresEntryConfirmation
                ? "上次专注异常中断，桌面已恢复。确认准备好后，请点击进入专注桌面。"
                : "登录准备    现在可以登录网站或直接退出。首次进入成功后，下次启动会自动进入专注桌面。",
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 16, 0)
        };
        var start = new Button
        {
            Content = "进入专注桌面", Style = (Style)FindResource("NavBtn"),
            Padding = new Thickness(22, 9, 22, 9), FontSize = 14,
            Foreground = new SolidColorBrush(Color.FromRgb(5, 32, 43)),
            Background = new SolidColorBrush(Color.FromRgb(99, 243, 212))
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(start, "enterDesktop");
        var panel = new DockPanel { Margin = new Thickness(18, 10, 18, 10) };
        DockPanel.SetDock(start, Dock.Right);
        panel.Children.Add(start);
        panel.Children.Add(label);
        var banner = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(14, 54, 72)), Child = panel,
            Visibility = automatic ? Visibility.Collapsed : Visibility.Visible
        };
        start.Click += async (_, _) => await EnterAsync();
        if (automatic) await EnterAsync();
        else ShowBanner();

        void ShowBanner()
        {
            if (banner.Parent == null)
            {
                Grid.SetRow(banner, MainLayout.RowDefinitions.Count);
                Grid.SetColumnSpan(banner, 2);
                MainLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                MainLayout.Children.Add(banner);
            }
            banner.Visibility = Visibility.Visible;
        }

        async Task EnterAsync()
        {
            if (!start.IsEnabled || _focus.IsActive || _closed) return;
            start.IsEnabled = false;
            label.Text = "正在检查首页、退出入口和桌面恢复服务…";
            try
            {
                await EnterWhenReadyAsync(_focus.EnterAsync);
                if (_closed) return;
                if (!_focus.IsActive || !CanEnterDesktop)
                    throw new InvalidOperationException("专注桌面未就绪。");
                ApplyFocusModeBounds();
                banner.Visibility = Visibility.Collapsed;
                PomoControl.SetPreviewMode(false);
                SyncHome();
                if (!automatic) FirstRunSetup.CompleteSetup();
                _focused.Restart();
            }
            catch (Exception ex)
            {
                if (_closed) return;
                if (_focus.IsActive) _focus.Recover();
                Session.Pomodoro.RecoverToPreview();
                ReturnToFocusDesk();
                var pending = _focus.HasRecoveryResponsibility;
                label.Text = pending ? "桌面还在恢复，请退出 Focus Desk 以完成自动恢复。" : $"尚未进入专注。{ex.Message}";
                ShowBanner();
                start.Content = "重新进入";
                start.IsEnabled = !pending;
                SyncHome();
            }
        }
    }
}
#endif
