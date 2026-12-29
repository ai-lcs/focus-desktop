using System.IO;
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
            var request = service.BeginIntent(entry.Id);
            check(service.RemoveEntry(entry.Id) && !service.IsCurrentIntent(request) &&
                (IntPtr)find.Invoke(service, [entry, child, true])! == IntPtr.Zero,
                "removed software cannot regain window access through a stale request");
            using var layout = new ExternalWindowLayout();
            var area = new DesktopRect(50, 50, 900, 600);
            var before = confirmation.RestoreBounds;
            check(await layout.FitAsync(child, area) && confirmation.RestoreBounds == before,
                "preserve owned dialog dimensions");
            await CheckStartupLayoutAsync(check);
            var pending = new ExternalAppEntry { Kind = ExternalAppEntry.ExecutableKind,
                Id = "missing", DisplayName = "Cancelled sample",
                ExecutablePath = System.IO.Path.Combine(AppContext.BaseDirectory, "CancelledSample.exe") };
            var first = service.BeginIntent(pending.Id);
            service.CancelRequests();
            check((await service.ActivateAsync(pending, first)).Superseded, "cancelled software request never activates");
        }
        finally { confirmation.Close(); dialog.Close(); }
    }

    internal static async Task CheckStartupLayoutAsync(Action<bool, string> check)
    {
        var window = new Window { Width = 220, Height = 160,
            ShowActivated = false, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, Left = 120, Top = 120 };
        try
        {
            window.Show();
            var hwnd = new WindowInteropHelper(window).Handle;
            // Reject sizing while the startup UI owns the frame.
            bool starting = true;
            int requests = 0;
            HwndSource.FromHwnd(hwnd)!.AddHook((IntPtr handle, int message, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (message == 0x0046) // WM_WINDOWPOSCHANGING
                {
                    const int noSize = 1;
                    int offset = 2 * IntPtr.Size + 4 * sizeof(int); // WINDOWPOS.flags
                    var flags = System.Runtime.InteropServices.Marshal.ReadInt32(l, offset);
                    if ((flags & noSize) == 0)
                    {
                        requests++;
                        if (starting) System.Runtime.InteropServices.Marshal.WriteInt32(l, offset, flags | noSize);
                    }
                }
                return IntPtr.Zero;
            });
            using var layout = new ExternalWindowLayout();
            var viewport = new DesktopRect(180, 140, 1080, 740);
            var fitting = layout.FitAsync(hwnd, viewport);
            await Task.Delay(180);
            starting = false;
            var result = await fitting;
            Console.WriteLine($"Startup layout: requests={requests}, result={result}, {layout.LastFailure}");
            if (!result) Console.WriteLine("Manual second click: " + await layout.FitAsync(hwnd, viewport));
            check(result && requests > 1, "single click survives transient startup size limit");

            starting = true;
            var current = true;
            var cancelled = layout.FitAsync(hwnd, new DesktopRect(180, 140, 960, 740), () => current);
            current = false;
            var count = requests;
            check(!await cancelled && requests == count, "cancelled fit does not move the window again");
        }
        finally { window.Close(); }
    }

    internal static int RunStartupChild()
    {
        var app = new System.Windows.Application();
        var splash = new Window { Width = 240, Height = 150, Title = "Startup fixture" };
        splash.Show();
        Thread.Sleep(1200); // The HWND exists but its thread cannot yet handle messages.
        var main = new Window { Width = 360, Height = 240, Title = "Ready fixture" };
        main.Show();
        splash.Close();
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "ready.txt"), Environment.ProcessId + "\n");
        _ = Task.Delay(5000).ContinueWith(_ => app.Dispatcher.InvokeAsync(main.Close));
        return app.Run();
    }

    internal static async Task CheckStartupChildAsync(Action<bool, string> check)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "StartupFixture.exe");
        File.Copy(Environment.ProcessPath!, exe);
        const string args = "--startup-child";
        var entry = new ExternalAppEntry
        {
            Id = ExternalAppEntry.CreateWin32StableId(exe, args, null), ExecutablePath = exe,
            Kind = ExternalAppEntry.ExecutableKind, DisplayName = "Startup fixture", Arguments = args
        };
        using var service = new ExternalAppWindowService([entry], null)
            { Viewport = new DesktopRect(180, 140, 1080, 740) };
        var ready = Path.Combine(AppContext.BaseDirectory, "ready.txt");
        var premature = false;
        var host = new Window { Width = 380, Height = 200, Topmost = true, Title = "Startup test" };
        try
        {
            host.Show();
            System.Windows.Automation.AutomationElement.FromHandle(new WindowInteropHelper(host).Handle).SetFocus();
            await Task.Delay(150);
            check(host.IsActive, "test host starts in foreground");
            service.WindowReady += () => { premature |= !File.Exists(ready); host.Topmost = false; };
            var first = service.ActivateAsync(entry);
            await Task.Delay(80);
            var second = await service.ActivateAsync(entry).WaitAsync(TimeSpan.FromSeconds(12));
            Console.WriteLine($"Startup child: activated={second.Activated}, error={second.Error}, premature={premature}");
            check((await first).Superseded && second.Activated && !host.Topmost && !premature
                && service.ForegroundEntryId == entry.Id && File.ReadAllLines(ready).Length == 1,
                "one launch survives a blocked splash and replacement window");
        }
        finally { host.Close(); }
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
