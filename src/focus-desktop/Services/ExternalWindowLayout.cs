using System.Runtime.InteropServices;

namespace focus_desktop.Services;

/// <summary>Temporarily fits selected root windows; restores their original placement.</summary>
internal sealed class ExternalWindowLayout : IDisposable
{
    internal string LastFailure { get; private set; } = "";
    private bool Fail(string reason) { LastFailure = reason; return false; }
    private readonly string _marker = "FocusDesk.DockLayout." + Guid.NewGuid().ToString("N");
    private readonly Dictionary<IntPtr, Placement> _original = new();
    private readonly HashSet<IntPtr> _fitted = new();
    private readonly object _captureGate = new();
    private bool _disposed;

    private static bool MatchesViewport(Rect frame, DesktopRect viewport) =>
        Math.Abs(frame.Left - viewport.Left) <= 1 && Math.Abs(frame.Top - viewport.Top) <= 1
            && Math.Abs(frame.Right - viewport.Right) <= 1 && Math.Abs(frame.Bottom - viewport.Bottom) <= 1;

    internal bool Capture(IntPtr window)
    {
        lock (_captureGate)
        {
            if (_disposed) return false;
            if (_original.ContainsKey(window) && GetProp(window, _marker) == new IntPtr(1)) return true;
            _original.Remove(window);
            _fitted.Remove(window);
            var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
            if (!GetWindowPlacement(window, ref placement) || !SetProp(window, _marker, new IntPtr(1))) return false;
            _original.Add(window, placement);
            return true;
        }
    }

    internal async Task<bool> FitAsync(IntPtr window, DesktopRect viewport, Func<bool>? current = null)
    {
        LastFailure = "";
        if (GetWindow(window, 4) != IntPtr.Zero) return true; // Preserve owned dialogs.
        if (current != null && !current()) return false;
        if (!Capture(window)) return Fail("placement unavailable");
#if FULL_DESKTOP
        bool StillCurrent() => !_disposed && GetProp(window, _marker) == new IntPtr(1)
            && (current == null || current());
        // A successful asynchronous SetWindowPos only queues the request. Startup
        // windows can ignore it, replace their frame or restore their saved size.
        foreach (var timeout in new[] { 200, 400, 800, 1200 })
        {
            if (!StillCurrent()) return false;
            if (GetWindow(window, 4) != IntPtr.Zero || !IsWindowEnabled(window))
                return Fail("window changed owner or opened a dialog");
            var fitted = await TryFitOnceAsync(window, viewport, timeout, StillCurrent);
            if (fitted.HasValue) return fitted.Value;
        }
        return false;
#else
        if (_fitted.Add(window))
        {
            PostMessage(window, 0x001A, new IntPtr(0x002F), IntPtr.Zero);
            // Custom-framed applications may maintain a maximized state without
            // reporting IsZoomed. Request their normal restore command as well.
            PostMessage(window, 0x0112, new IntPtr(0xF120), IntPtr.Zero);
            await Task.Delay(32);
        }
        if (GetProp(window, _marker) != new IntPtr(1)) return false;
        return await TryFitOnceAsync(window, viewport, 600, () => GetProp(window, _marker) == new IntPtr(1)) == true;
#endif
    }

    // Only a timeout is retryable. Never retry a denied move or an obsolete request.
    private async Task<bool?> TryFitOnceAsync(IntPtr window, DesktopRect viewport, int timeout, Func<bool> stillCurrent)
    {
        LastFailure = "";
        var started = Environment.TickCount64;
        if (IsZoomed(window) || IsIconic(window))
        {
#if FULL_DESKTOP
            // SW_SHOWNOACTIVATE restores without requesting the foreground.
            if (!ShowWindowAsync(window, 4)) return Fail("restore denied");
            _fitted.Add(window);
            while (IsZoomed(window) || IsIconic(window))
            {
                await Task.Delay(16);
                if (!stillCurrent()) return false;
                if (Environment.TickCount64 - started >= timeout)
                {
                    LastFailure = "restore not acknowledged";
                    return null;
                }
            }
#else
            ShowWindowAsync(window, 9);
            for (var attempt = 0; attempt < 30 && (IsZoomed(window) || IsIconic(window)); attempt++)
                await Task.Delay(16);
#endif
            if (GetProp(window, _marker) != new IntPtr(1) || IsZoomed(window) || IsIconic(window)) return Fail("restore not acknowledged");
        }
        if (!GetWindowRect(window, out var rect)) return Fail("window disappeared before sizing");
        var frame = rect;
        if (DwmGetWindowAttribute(window, 9, out Rect measured, Marshal.SizeOf<Rect>()) == 0) frame = measured;
#if FULL_DESKTOP
        if (MatchesViewport(frame, viewport)) return true;
#endif
        var left = viewport.Left - (frame.Left - rect.Left);
        var top = viewport.Top - (frame.Top - rect.Top);
        var right = viewport.Right + (rect.Right - frame.Right);
        var bottom = viewport.Bottom + (rect.Bottom - frame.Bottom);
        if (!SetWindowPos(window, IntPtr.Zero, left, top, right - left, bottom - top, 0x0010 | 0x0004 | 0x0200 | 0x4000)) return Fail("position denied");
#if FULL_DESKTOP
        _fitted.Add(window);
#endif
        do
        {
            if (!stillCurrent()) return false;
            if (DwmGetWindowAttribute(window, 9, out measured, Marshal.SizeOf<Rect>()) != 0
                && !GetWindowRect(window, out measured)) return Fail("window disappeared while sizing");
            if (MatchesViewport(measured, viewport)) return true;
            await Task.Delay(16);
        } while (Environment.TickCount64 - started < timeout);
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromWindow(window, 2), ref monitor);
        LastFailure = $"expected {viewport.Left},{viewport.Top},{viewport.Right},{viewport.Bottom}; actual {measured.Left},{measured.Top},{measured.Right},{measured.Bottom}; workBottom={monitor.Work.Bottom}; window {rect.Left},{rect.Top},{rect.Right},{rect.Bottom}";
        return null;
    }

    public void Dispose()
    {
        lock (_captureGate)
        {
            _disposed = true;
            foreach (var (window, saved) in _original)
            {
                // Properties disappear with the HWND: do not restore a recycled handle.
                if (GetProp(window, _marker) != new IntPtr(1)) continue;
                var placement = saved;
                placement.Flags |= 4; // WPF_ASYNCWINDOWPLACEMENT: do not wait on a foreign UI thread.
                if (_fitted.Contains(window) && !SetWindowPlacement(window, ref placement))
                    CrashReporter.Write(new InvalidOperationException("外部窗口原位置未能恢复。"), "external-window-layout");
                RemoveProp(window, _marker);
            }
            _original.Clear();
            _fitted.Clear();
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement
    {
        public int Length, Flags, ShowCommand;
        public Point MinPosition, MaxPosition;
        public Rect NormalPosition;
    }
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetProp(IntPtr hwnd, string name, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr hwnd, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr RemoveProp(IntPtr hwnd, string name);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
