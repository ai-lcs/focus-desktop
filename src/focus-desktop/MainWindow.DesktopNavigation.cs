#if FULL_DESKTOP
using System.Windows;
using System.Windows.Interop;
using focus_desktop.Services;

namespace focus_desktop;

public partial class MainWindow
{
    private DockWindow? _desktopDock;
    private Window DialogOwner => _desktopDock != null && _softwareWindows?.HasSelectedWindow == true ? _desktopDock : this;
    internal bool DesktopNavigationDetached => _desktopDock != null;

    internal void ReportViewportFailure()
    {
        ReturnToFocusDesk();
        SetSoftwareNotice("外部应用未能适配新的工作区，已返回 Focus Desk。");
    }

    internal FrameworkElement DetachDesktopSidebar(DockWindow dock)
    {
        _desktopDock = dock;
        // Reserve the original insets until both independent windows are visible.
        MainLayout.ColumnDefinitions[0].Width = new GridLength(_bars.Sidebar.ActualWidth);
        MainLayout.Children.Remove(_bars.Sidebar);
        return _bars.Sidebar;
    }

    internal void RestoreDesktopSidebar()
    {
        if (_desktopDock == null) return;
        (PresentationSource.FromVisual(this) as HwndSource)?.RemoveHook(DesktopWindowProc);
        _desktopDock = null;
        MainLayout.ColumnDefinitions[0].Width = GridLength.Auto;
        MainLayout.Children.Add(_bars.Sidebar);
    }

    private IntPtr DesktopWindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_desktopDock != null && _desktopDock.TryGetAppBarLayout(out var layout))
            AppBarWindowService.GuardDesktopWindow(this, message, wParam, lParam, layout.WorkArea, ref handled);
        return IntPtr.Zero;
    }

    internal FrameworkElement DetachDesktopHeader()
    {
        MainLayout.Children.Remove(_bars.Header);
        return _bars.Header;
    }

    internal void CompleteDesktopNavigationTransfer()
    {
        (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(DesktopWindowProc);
        MainLayout.ColumnDefinitions[0].Width = GridLength.Auto;
        MainLayout.RowDefinitions[0].Height = new GridLength(0);
    }

    internal void RestoreDesktopHeader()
    {
        MainLayout.Children.Add(_bars.Header);
        MainLayout.RowDefinitions[0].Height = new GridLength(52);
    }
}
#endif
