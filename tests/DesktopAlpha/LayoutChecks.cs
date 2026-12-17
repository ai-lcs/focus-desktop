using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using focus_desktop.Services;

internal static class LayoutChecks
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr hwnd, bool enabled);

    internal static async Task CheckWindowsAsync(Window main, Action<bool, string> check)
    {
        var dialog = new Window { Width = 310, Height = 125, Owner = main, ShowActivated = false,
            ShowInTaskbar = false, Left = -14000, Top = -14000 };
        var confirmation = new Window { Width = 210, Height = 95, ShowActivated = false,
            ShowInTaskbar = false, Left = -14000, Top = -14000 };
        try
        {
            dialog.Show();
            confirmation.Owner = dialog;
            confirmation.Show();
            var parent = new WindowInteropHelper(dialog).Handle;
            var child = new WindowInteropHelper(confirmation).Handle;
            var entry = new ExternalAppEntry { Kind = ExternalAppEntry.ExecutableKind,
                Id = "fixture", DisplayName = "Fixture", ExecutablePath = Environment.ProcessPath };
            using var service = new ExternalAppWindowService([entry], null);
            EnableWindow(parent, false);
            var root = new WindowInteropHelper(main).Handle;
            check(ExternalAppWindowService.IsEnabledOwnedDialog(root, child)
                && ExternalAppWindowService.IsEnabledOwnedDialog(parent, child)
                && !ExternalAppWindowService.IsEnabledOwnedDialog(root, parent)
                && !ExternalAppWindowService.IsEnabledOwnedDialog(child, root),
                "activation accepts the enabled nested dialog only within the requested owner chain");
            var find = typeof(ExternalAppWindowService).GetMethod("FindWindow", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var selected = (IntPtr)find.Invoke(service, [entry, parent, true])!;
            check(selected == child, "nested confirmation preferred over disabled parent");
            using var layout = new ExternalWindowLayout();
            var area = new DesktopRect(50, 50, 900, 600);
            var before = confirmation.RestoreBounds;
            check(await layout.FitAsync(child, area) && confirmation.RestoreBounds == before,
                "preserve owned dialog dimensions");
            var pending = new ExternalAppEntry { Kind = ExternalAppEntry.ExecutableKind,
                Id = "missing", DisplayName = "Cancelled sample",
                ExecutablePath = System.IO.Path.Combine(AppContext.BaseDirectory, "CancelledSample.exe") };
            var first = service.BeginIntent(pending.Id);
            service.CancelRequests();
            check((await service.ActivateAsync(pending, first)).Superseded, "cancelled software request never activates");
        }
        finally { confirmation.Close(); dialog.Close(); }
    }

    internal static void Run(Action<bool, string> check)
    {
        foreach (var (width, height, dpi) in new[] { (1920, 1080, 96), (1600, 900, 120), (2560, 1440, 144), (2560, 1600, 192) })
        {
            var monitor = new DesktopRect(0, 0, width, height);
            var left = 88 * dpi / 96;
            var top = 52 * dpi / 96;
            var work = new DesktopRect(left, top, width - 40, height - 80);
            var header = AppBarWindowService.DesktopLayout(new DesktopRect(0, 0, work.Right, top),
                monitor, work, true, true);
            var rail = AppBarWindowService.DesktopLayout(new DesktopRect(0, top, left, work.Bottom),
                monitor, work, true, false);
            check(header.ApprovedBounds == new DesktopRect(0, 0, width, top)
                && rail.ApprovedBounds == new DesktopRect(0, top, left, height)
                && header.WorkArea == new DesktopRect(left, top, width, height)
                && rail.WorkArea == header.WorkArea, $"fixed A2 bars and viewport at {width}x{height}, {dpi} DPI");
        }

        check(AppBarWindowService.IsMinimizeCommand(0x0112, new IntPtr(0xF023))
            && !AppBarWindowService.IsMinimizeCommand(0x0112, new IntPtr(0xF060))
            && !AppBarWindowService.IsMinimizeCommand(0x0100, new IntPtr(0xF020)),
            "block system minimize while preserving close and keyboard input");
    }
}
