using System.Windows;
using focus_desktop.Services;

namespace focus_desktop;

/// <summary>Hosts the existing controls; no duplicate tabs, browser or timer.</summary>
internal sealed class TopBarWindow : Window
{
    private readonly AppBarWindowService _appBar;
    private bool _restored;

    internal bool IsAppBarReleased => !_appBar.IsRegistered;
    internal AppBarLayout? Layout => _appBar.Layout;

    internal TopBarWindow(MainWindow main, bool fullScreen, Func<int> leftBoundary)
    {
        Title = "Focus Desk 顶部栏";
        WindowTransitions.Disable(this);
#if DESKTOP_ALPHA
        Height = 52;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = 0;
        Background = main.MainLayout.Background;
        Closing += (_, e) => e.Cancel = !IsAppBarReleased;
#else
        Height = 44;
#endif
        Width = SystemParameters.PrimaryScreenWidth;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
#if DESKTOP_ALPHA
        Content = main.DetachDesktopHeader();
#else
        Content = main.DetachHeader();
#endif
        _appBar = new AppBarWindowService(this, fullScreen, topEdge: true, leftBoundary: leftBoundary);
#if !DESKTOP_ALPHA
        _appBar.LayoutChanged += layout => { if (layout is { } current) main.ApplyAppBarWorkArea(current.WorkArea); };
#endif
        Closed += (_, _) =>
        {
            _appBar.Dispose();
            Content = null;
#if DESKTOP_ALPHA
            main.RestoreDesktopHeader();
#else
            main.RestoreHeader();
#endif
            _restored = true;
        };
    }

#if DESKTOP_ALPHA
    internal AppBarWindowService AppBar => _appBar;
#endif

    internal bool TryShow(bool registerAppBar, Action<string> failure)
    {
        _appBar.RegistrationLost += failure;
        WindowTransitions.SetVisible(this, false);
        Show();
        if (registerAppBar)
        {
            var registered = _appBar.Register();
            if (registered) WindowTransitions.SetVisible(this, true);
            return registered;
        }
#if DESKTOP_ALPHA
        Left = Top = 0;
#else
        Left = 96;
        Top = 0;
        Width = Math.Max(1, SystemParameters.PrimaryScreenWidth - 96);
#endif
        WindowTransitions.SetVisible(this, true);
        return true;
    }

    internal bool Release()
    {
        if (_restored) return true;
        WindowTransitions.SetVisible(this, false);
        if (!_appBar.Release()) return false;
        if (!_restored) Close();
        return _restored;
    }
}
