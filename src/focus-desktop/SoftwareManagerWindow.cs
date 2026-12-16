#if INTEGRATION
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using focus_desktop.Services;
using WpfButton = System.Windows.Controls.Button;

namespace focus_desktop;

internal sealed class SoftwareManagerWindow : Window
{
    private readonly ExternalAppSelectionControl _picker = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };
    private readonly AppSettings _settings;

    public IReadOnlyList<ExternalAppEntry> Entries { get; private set; } = [];

    public SoftwareManagerWindow(AppSettings settings)
    {
        _settings = settings;
        Title = "软件管理";
        AutomationProperties.SetAutomationId(this, "SoftwareManagerWindow");
        AutomationProperties.SetAutomationId(_picker, "ExternalAppsPicker");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Width = Math.Min(810, SystemParameters.WorkArea.Width);
        Height = Math.Min(690, SystemParameters.WorkArea.Height);
        MinWidth = 610;
        MinHeight = 480;
        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(11, 33, 51));
        FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI");
        FontSize = 14;

        var layout = new DockPanel { Margin = new Thickness(24, 18, 24, 20) };
        Content = layout;
        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        var save = new WpfButton
        {
            Content = "保存", IsEnabled = false, Padding = new Thickness(26, 9, 26, 9),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(99, 243, 212)),
            Foreground = Background, Margin = new Thickness(10, 0, 0, 0),
        };
        var cancel = new WpfButton { Content = "取消", IsCancel = true, Padding = save.Padding };
        AutomationProperties.SetAutomationId(save, "SoftwareManagerSave");
        AutomationProperties.SetAutomationId(cancel, "SoftwareManagerCancel");
        foreach (var button in new[] { save, cancel })
        {
            button.Style = (Style)FindResource("NavBtn");
            DockPanel.SetDock(button, Dock.Right);
            footer.Children.Add(button);
        }
        save.IsEnabledChanged += (_, _) => save.Opacity = save.IsEnabled ? 1 : 0.5;
        save.Opacity = 0.5;
        save.Click += Save_Click;
        AutomationProperties.SetAutomationId(_error, "SoftwareManagerError");
        _error.Foreground = System.Windows.Media.Brushes.PeachPuff;
        _error.Margin = new Thickness(0, 0, 12, 0);
        footer.Children.Add(_error);

        layout.Children.Add(_picker);
        _picker.PrepareManager(settings.ExternalApps ?? []);
        _picker.IsReadyChanged += ready => save.IsEnabled = ready;
        Loaded += async (_, _) => await _picker.InitializeAsync();
        Closed += (_, _) => _picker.CancelPendingOperations();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_picker.IsReady) return;
        var entries = _picker.GetSelectedEntries();
        try
        {
            var current = AppSettings.LoadOrDefault(out var status);
            if (_settings.IsTransient || status != AppSettings.ConfigLoadStatus.Valid || !current.IsConfigured())
                throw new InvalidOperationException("无法读取有效配置，请检查配置文件。");
            if (current.ExternalAppsConfirmed != _settings.ExternalAppsConfirmed ||
                JsonSerializer.Serialize(current.ExternalApps) != JsonSerializer.Serialize(_settings.ExternalApps))
                throw new InvalidOperationException("软件列表已更改，请关闭后重新打开。");

            current.ExternalAppsConfirmed = true;
            current.ExternalApps = entries;
            current.Save();
        }
        catch (Exception ex)
        {
            _error.Text = $"保存失败，原配置仍保留。{ex.Message}";
            return;
        }

        Entries = entries;
        DialogResult = true;
    }
}
#endif
