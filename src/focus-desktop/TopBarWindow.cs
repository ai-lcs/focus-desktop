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
#if FULL_DESKTOP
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
#if !FULL_DESKTOP
        Content = main.DetachHeader();
#endif
        _appBar = new AppBarWindowService(this, fullScreen, topEdge: true, leftBoundary: leftBoundary);
#if !FULL_DESKTOP
        _appBar.LayoutChanged += layout => { if (layout is { } current) main.ApplyAppBarWorkArea(current.WorkArea); };
#endif
        Closed += (_, _) =>
        {
            _appBar.Dispose();
#if FULL_DESKTOP
            if (Content != null)
            {
                Content = null;
                main.RestoreDesktopHeader();
            }
#else
            Content = null;
            main.RestoreHeader();
#endif
            _restored = true;
        };
    }

#if FULL_DESKTOP
    internal AppBarWindowService AppBar => _appBar;
#endif

    internal bool TryShow(bool registerAppBar, Action<string> failure)
    {
        _appBar.RegistrationLost += failure;
        WindowTransitions.SetVisible(this, false);
        Show();
#if FULL_DESKTOP
        // Both bars stay cloaked until their final positions and controls are ready.
        return !registerAppBar || _appBar.Register();
#else
        if (registerAppBar)
        {
            var registered = _appBar.Register();
            if (registered) WindowTransitions.SetVisible(this, true);
            return registered;
        }
        Left = 96;
        Top = 0;
        Width = Math.Max(1, SystemParameters.PrimaryScreenWidth - 96);
        WindowTransitions.SetVisible(this, true);
        return true;
#endif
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
