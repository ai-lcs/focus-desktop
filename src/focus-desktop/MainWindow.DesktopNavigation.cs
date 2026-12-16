#if DESKTOP_ALPHA
using System.Windows;

namespace focus_desktop;

public partial class MainWindow
{
    private DockWindow? _desktopDock;
    internal bool DesktopNavigationDetached => _desktopDock != null;
    internal bool RailVisible => _railVisible;

    internal void ReportViewportFailure()
    {
        _softwareWindows?.CancelRequests();
        ReturnToFocusDesk();
        SetSoftwareNotice("外部应用未能适配新的工作区，已返回 Focus Desk。");
    }

    internal FrameworkElement DetachDesktopSidebar(DockWindow dock)
    {
        _desktopDock = dock;
        MainLayout.Children.Remove(_bars.Sidebar);
        return _bars.Sidebar;
    }

    internal void RestoreDesktopSidebar()
    {
        if (_desktopDock == null) return;
        _desktopDock = null;
        MainLayout.Children.Add(_bars.Sidebar);
        _bars.SetRailVisible(_railVisible);
    }

    internal FrameworkElement DetachDesktopHeader()
    {
        MainLayout.Children.Remove(_bars.Header);
        MainLayout.RowDefinitions[0].Height = new GridLength(0);
        return _bars.Header;
    }

    internal void RestoreDesktopHeader()
    {
        MainLayout.Children.Add(_bars.Header);
        MainLayout.RowDefinitions[0].Height = new GridLength(52);
    }
}
#endif
