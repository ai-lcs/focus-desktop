using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using focus_desktop.Services;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Cursors = System.Windows.Input.Cursors;

namespace focus_desktop;

/// <summary>One audio state and one brightness writer for both launcher locations.</summary>
internal sealed class SystemControls : IDisposable
{
    private readonly BrightnessService _brightness = new();
    private readonly Popup _popup;
    private readonly Slider _volume = Slider("系统音量");
    private readonly Slider _light = Slider("内屏亮度");
    private readonly TextBlock _volumeText = Label("—");
    private readonly TextBlock _lightText = Label("—");
    private readonly TextBlock _volumeLabel = Label("音量");
    private readonly TextBlock _lightLabel = Label("亮度");
    private readonly TextBlock _error = Label("正在读取内屏亮度…");
    private readonly Button _speaker;
    private readonly Button _mute;
    private readonly StackPanel _audio;
    private readonly StackPanel _lighting;
    private readonly TextBlock _audioError = Label("");
    private bool _showingAudio;
    private bool _closedOnLauncher;
    private readonly Border _panel;
    private readonly Grid _grid;
    private readonly Border _inlineHost = new() { Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _volumePoll = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly DispatcherTimer _brightnessPoll = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _brightnessSession;
    private readonly DispatcherTimer _writeDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private bool _syncing;
    private bool _volumeDragging;
    private bool _lightDragging;
    private bool _reading;
    private bool _writing;
    private bool _disposed;
    private int? _pendingBrightness;
    private bool _atDock;

    internal StackPanel Host { get; } = new();
    internal StackPanel Launchers { get; } = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    internal bool AtDock
    {
        get => _atDock;
        set
        {
            Close();
            _popup.Child = null;
            _inlineHost.Child = null;
            _atDock = value;
            _panel.Width = value ? double.NaN : 224;
            _grid.Margin = new Thickness(value ? 4 : 16);
            _panel.BorderThickness = new Thickness(value ? 0 : 1);
            _error.MaxWidth = value ? 80 : 192;
            foreach (var label in new[] { _volumeLabel, _lightLabel, _volumeText, _lightText })
                label.FontSize = value ? 11 : 14;
            if (value) _inlineHost.Child = _panel;
            else _popup.Child = _panel;
        }
    }

    internal SystemControls()
    {
        _speaker = IconButton("\uE767", "展开或收起音量");
        var sun = IconButton("\uE706", "展开或收起亮度");
        Launchers.Children.Add(_speaker);
        Launchers.Children.Add(sun);
        Host.Children.Add(_inlineHost);
        Host.Children.Add(Launchers);
        _mute = IconButton("\uE767", "静音所有输出设备");
        System.Windows.Automation.AutomationProperties.SetAutomationId(_mute, "SystemMute");
        _mute.Click += (_, _) =>
        {
            VolumeHelper.ToggleMute();
            var error = VolumeHelper.LastError;
            SyncVolume();
            _audioError.Text = error ?? "";
        };

        var grid = new Grid { Margin = new Thickness(16), Focusable = true };
        _grid = grid;
        var audio = Column(_volumeLabel, _volumeText, _volume);
        _audio = audio;
#if !INTEGRATION
        audio.Children.Add(_mute);
#endif
        _audioError.FontSize = 10;
        _audioError.TextWrapping = TextWrapping.Wrap;
        audio.Children.Add(_audioError);
        var light = Column(_lightLabel, _lightText, _light);
        _lighting = light;
        light.Visibility = Visibility.Hidden;
        grid.Children.Add(audio);
        grid.Children.Add(light);
        _error.FontSize = 11;
        _error.TextWrapping = TextWrapping.Wrap;
        _error.MaxWidth = 192;
        _error.MaxHeight = 60;
        _error.Margin = new Thickness(0, 10, 0, 0);
        light.Children.Add(_error);
#if INTEGRATION
        _audioError.Style = new Style(typeof(TextBlock))
        {
            Triggers = { new Trigger { Property = TextBlock.TextProperty, Value = "",
                Setters = { new Setter(UIElement.VisibilityProperty, Visibility.Collapsed) } } }
        };
        _popup = TidePopup.Create(grid);
        _panel = (Border)_popup.Child;
#else
        _panel = new Border { Background = new SolidColorBrush(Color.FromRgb(37, 42, 51)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(95, 107, 126)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Child = grid, Width = 224 };
        _popup = new Popup
        {
            StaysOpen = false, AllowsTransparency = true,
            Child = _panel,
        };
#endif
        grid.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        _popup.Closed += (_, _) => _closedOnLauncher = _speaker.IsMouseOver || sun.IsMouseOver;
        void Toggle(bool audio, Button anchor)
        {
            var open = AtDock ? _inlineHost.Visibility == Visibility.Visible : _popup.IsOpen;
            if ((open || _closedOnLauncher) && _showingAudio == audio)
            {
                _closedOnLauncher = false;
                Close();
                return;
            }
            _closedOnLauncher = false;
            _showingAudio = audio;
#if INTEGRATION
            const Visibility inactive = Visibility.Collapsed;
#else
            const Visibility inactive = Visibility.Hidden;
#endif
            _audio.Visibility = audio ? Visibility.Visible : inactive;
            _lighting.Visibility = audio ? inactive : Visibility.Visible;
            if (AtDock) _inlineHost.Visibility = Visibility.Visible;
            else
            {
#if INTEGRATION
                TidePopup.Show(_popup, anchor);
#else
                _popup.PlacementTarget = anchor;
                _popup.Placement = PlacementMode.Bottom;
                _popup.IsOpen = true;
#endif
            }
            grid.Focus();
        }
        _speaker.Click += (_, _) => Toggle(true, _speaker);
        sun.Click += (_, _) => Toggle(false, sun);
        TrackDrag(_volume, value => _volumeDragging = value);
        TrackDrag(_light, value => _lightDragging = value);
        _volume.ValueChanged += (_, e) =>
        {
            if (_syncing) return;
            VolumeHelper.Set((int)e.NewValue);
            var error = VolumeHelper.LastError;
            SyncVolume();
            _audioError.Text = error ?? "";
        };
        _light.ValueChanged += (_, e) =>
        {
            if (_syncing) return;
            _lightText.Text = $"{(int)e.NewValue}%";
            _pendingBrightness = (int)e.NewValue;
            if (!_writeDelay.IsEnabled) _writeDelay.Start();
        };
        _writeDelay.Tick += async (_, _) => { _writeDelay.Stop(); await WriteBrightnessAsync(); };
        // The launcher shows all-output mute even when the audio panel is closed.
        _volumePoll.Tick += (_, _) => { if (!_volumeDragging) SyncVolume(); };
        Host.IsVisibleChanged += (_, _) =>
        {
            _volumePoll.IsEnabled = !_disposed && Host.IsVisible;
#if INTEGRATION
            // Enumerating all playback endpoints must not hold up the first layout.
            if (_volumePoll.IsEnabled)
                Host.Dispatcher.InvokeAsync(() =>
                {
                    if (_volumePoll.IsEnabled && !_audio.IsVisible && !_volumeDragging)
                        SyncVolume();
                }, DispatcherPriority.ContextIdle);
#else
            if (_volumePoll.IsEnabled) SyncVolume();
#endif
        };
        _audio.IsVisibleChanged += (_, _) =>
        {
            _volumePoll.Interval = TimeSpan.FromSeconds(_audio.IsVisible ? 1 : 10);
            if (!_disposed && _audio.IsVisible) SyncVolume();
        };

        _light.IsEnabled = false;
        _brightnessPoll.Tick += async (_, _) => await ReadBrightnessAsync();
        _lighting.IsVisibleChanged += (_, _) =>
        {
            // Both popup dismissal and inline panel switches invalidate an in-flight read.
            _brightnessSession++;
            _brightnessPoll.IsEnabled = !_disposed && _lighting.IsVisible;
            if (_brightnessPoll.IsEnabled) _ = ReadBrightnessAsync();
        };
    }

    private void SyncVolume()
    {
        _syncing = true;
        try
        {
            var ready = VolumeHelper.TryRead(out var percent, out var muted);
            _volume.IsEnabled = _mute.IsEnabled = ready;
            _audioError.Text = ready ? "" : VolumeHelper.LastError ?? "声音设备不可用";
            _volumeText.Text = ready ? $"{percent}%" : "不可用";
            if (!_volumeDragging && ready) _volume.Value = percent;
            ((TextBlock)_speaker.Content).Text = muted ? "\uE74F" : "\uE767";
            ((TextBlock)_mute.Content).Text = muted ? "\uE74F" : "\uE767";
            _mute.ToolTip = muted ? "取消所有输出设备静音" : "静音所有输出设备";
            System.Windows.Automation.AutomationProperties.SetName(_mute, (string)_mute.ToolTip);
        }
        finally { _syncing = false; }
    }

    private async Task ReadBrightnessAsync()
    {
        if (!_brightnessPoll.IsEnabled || _reading || _writing || _lightDragging || _pendingBrightness != null) return;
        var session = _brightnessSession;
        _reading = true;
        try
        {
            var state = await _brightness.ReadAsync();
            if (!_disposed && session == _brightnessSession && !_lightDragging && _pendingBrightness == null && !_writing) ApplyBrightness(state);
        }
        finally
        {
            _reading = false;
            if (session != _brightnessSession && _brightnessPoll.IsEnabled) _ = ReadBrightnessAsync();
        }
    }

    private async Task WriteBrightnessAsync()
    {
        if (_disposed || _writing || _pendingBrightness is not { } value) return;
        _pendingBrightness = null;
        _writing = true;
        try
        {
            var state = await _brightness.SetAsync(value);
            if (!_disposed && _pendingBrightness == null) ApplyBrightness(state);
        }
        finally
        {
            _writing = false;
            if (!_disposed && _pendingBrightness != null) _writeDelay.Start();
        }
    }

    private void ApplyBrightness(BrightnessState state)
    {
        _syncing = true;
        try
        {
            _light.IsEnabled = state.Percent != null;
            _lightText.Text = state.Percent is { } percent ? $"{percent}%" : "不可用";
            if (state.Percent is { } value && !_lightDragging) _light.Value = value;
            _error.Text = state.Error ?? "";
            _error.ToolTip = state.Error;
            _error.Visibility = state.Error == null ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { _syncing = false; }
    }

    internal void Close()
    {
        _popup.IsOpen = false;
        _closedOnLauncher = false;
        _inlineHost.Visibility = Visibility.Collapsed;
    }

    public void Dispose()
    {
        _disposed = true;
        _volumePoll.Stop();
        _brightnessPoll.Stop();
        _writeDelay.Stop();
        Close();
    }

    private static void TrackDrag(Slider slider, Action<bool> set)
    {
        slider.PreviewMouseLeftButtonDown += (_, _) => set(true);
        slider.PreviewMouseLeftButtonUp += (_, _) => set(false);
        slider.LostMouseCapture += (_, _) => set(false);
    }

    private static Slider Slider(string name)
    {
#if INTEGRATION
        var slider = new Slider { Minimum = 0, Maximum = 100, Height = 34,
            Style = (Style)Application.Current.FindResource("SlimSlider"), IsMoveToPointEnabled = true,
            IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(10, 0, 4, 0) };
#else
        var slider = new Slider { Minimum = 0, Maximum = 100, Orientation = Orientation.Vertical,
            Height = 180, Width = 32, IsSnapToTickEnabled = true, TickFrequency = 1,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
#endif
        System.Windows.Automation.AutomationProperties.SetName(slider, name);
        return slider;
    }

    private static TextBlock Label(string text) => new() { Text = text, Foreground = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center, FontSize = 14 };

    private StackPanel Column(TextBlock name, TextBlock value, Slider slider)
    {
#if INTEGRATION
        name.Text = slider == _volume ? "系统音量" : "内屏亮度";
        FrameworkElement icon = slider == _volume ? _mute : new TextBlock
        {
            Text = "\uE706", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18,
            Width = 38, Foreground = Brushes.White, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        return new StackPanel { Children = { TidePopup.Header(name, value),
            new DockPanel { Height = 38, Children = { icon, slider } } } };
#else
        var panel = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
        panel.Children.Add(name);
        panel.Children.Add(value);
        panel.Children.Add(slider);
        return panel;
#endif
    }

    private static Button IconButton(string glyph, string name)
    {
        var button = new Button { Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 18, Foreground = Brushes.White }, ToolTip = name,
            Width = 34, Height = 34, Margin = new Thickness(2), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
#if INTEGRATION
        button.Style = (Style)Application.Current.FindResource("NavBtn");
        button.Padding = new Thickness(0);
        button.MouseEnter += (_, _) => button.Background = new SolidColorBrush(Color.FromArgb(26, 99, 243, 212));
        button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
#endif
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        return button;
    }
}
