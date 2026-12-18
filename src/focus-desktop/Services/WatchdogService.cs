using System.IO;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace focus_desktop.Services;

/// <summary>
/// 看门狗（Umbra watchdog 模式的轻量移植）：
/// Enter() 时通过同一二进制的硬链接名启动 focus-desktop-watchdog.exe --watchdog &lt;pid&gt;，
/// 它每 2 秒检查主进程存活 + 脏标志：
///   - 主进程死了且会话 generation 仍匹配，取得桌面及配置目录协调权后才恢复
///   - 脏标志=false（正常退出已恢复），自行退出
/// 主进程 Exit()/Recover() 时主动杀掉 watchdog。
/// 不是常驻 daemon：只在 focus session 期间存在，与主进程同生命周期。
/// watchdog 自己失败时，恢复标记保留，由启动自愈或手动恢复接手。
/// </summary>
public static class WatchdogService
{
    public const string ProcessName = "focus-desktop-watchdog";

    private static Process? _watchdog;
    private static readonly string WatchdogPath = Path.Combine(AppContext.BaseDirectory, $"{ProcessName}.exe");
    public static string WatchdogExecutablePath => WatchdogPath;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);

#if FULL_DESKTOP
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    private static EventWaitHandle? _heartbeat;
    private static System.Windows.Threading.DispatcherTimer? _pulse;

    internal static int CountMissedPulses(int missed, bool received, long intervalMs) =>
        received || intervalMs > 5000 ? 0 : missed + 1;

    internal static bool IsRunning => _watchdog is { HasExited: false };

    internal static async Task LaunchConfirmedAsync(string generation, Action unexpectedExit)
    {
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, "FocusDesk.Ready." + generation);
        _heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, "FocusDesk.Pulse." + generation);
        _pulse = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pulse.Tick += (_, _) => _heartbeat?.Set();
        _pulse.Start();
        Launch(generation);
        if (!IsRunning || !await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(8))) || !IsRunning)
            throw new InvalidOperationException("恢复进程未能启动，已取消进入专注。");

        // Stop clears ownership first. Ignore a queued exit from a previous session.
        var watchdog = _watchdog!;
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        watchdog.Exited += (_, _) => dispatcher.BeginInvoke(new Action(() =>
        {
            if (_watchdog == watchdog) unexpectedExit();
        }));
        watchdog.EnableRaisingEvents = true;
    }
#endif

    public static void Launch(string sessionGeneration)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || string.IsNullOrWhiteSpace(sessionGeneration)) return;
            using var current = Process.GetCurrentProcess();
            var parentStartTicks = current.StartTime.ToUniversalTime().Ticks;
            var watchdogExe = PrepareWatchdogExecutable(exe);
            var psi = new ProcessStartInfo
            {
                FileName = watchdogExe,
                Arguments = $"--watchdog {current.Id} {parentStartTicks} {sessionGeneration}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            _watchdog = Process.Start(psi);
        }
        catch (Exception ex)
        {
            // 完整版还会核对就绪信号，启动失败时不得接管。
            CrashReporter.Write(ex, "watchdog-launch-failed");
        }
    }

    public static void Stop()
    {
#if FULL_DESKTOP
        _pulse?.Stop();
        _pulse = null;
        _heartbeat?.Dispose();
        _heartbeat = null;
#endif
        var watchdog = _watchdog;
        _watchdog = null;
        try
        {
            if (watchdog != null && !watchdog.HasExited)
            {
                watchdog.Kill();
                watchdog.WaitForExit(2000);
            }
        }
        catch { }
        finally { watchdog?.Dispose(); }

        TryDeleteWatchdogLink();
    }

    /// <summary>
    /// 同一 NTFS 文件使用独立镜像名启动：不复制大文件，也避免按名称结束主程序时误杀看门狗。
    /// 硬链接不可用（只读目录/非 NTFS）时回退原路径，保留旧恢复能力。
    /// </summary>
    private static string PrepareWatchdogExecutable(string exe)
    {
        try
        {
            TryDeleteWatchdogLink();
            if (CreateHardLink(WatchdogPath, exe, IntPtr.Zero))
                return WatchdogPath;

            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法创建独立看门狗硬链接");
        }
        catch (Exception ex)
        {
            CrashReporter.Write(ex, "watchdog-alias-failed");
            return exe;
        }
    }

    private static void TryDeleteWatchdogLink()
    {
        try
        {
            if (File.Exists(WatchdogPath)) File.Delete(WatchdogPath);
        }
        catch { }
    }

    /// <summary>--watchdog 参数的进程侧主循环。返回进程退出码。</summary>
    public static int RunLoop(int parentPid, long expectedStartTicks, string expectedGeneration)
    {
        try
        {
            if (parentPid <= 0 || expectedStartTicks <= 0 || string.IsNullOrWhiteSpace(expectedGeneration))
                return 1;

#if FULL_DESKTOP
            if (!RecoveryService.MatchesWatchdogParent(expectedGeneration, parentPid, expectedStartTicks)
                || !EventWaitHandle.TryOpenExisting("FocusDesk.Ready." + expectedGeneration, out var ready))
                return 1;
            using var pulse = EventWaitHandle.OpenExisting("FocusDesk.Pulse." + expectedGeneration);
            using (ready) ready.Set();
            var missed = 0;
            Task warning = Task.CompletedTask;
            var lastCheck = Environment.TickCount64;
#endif
            // The process handle signals immediately on exit, even between polling ticks.
            try
            {
                using var parent = Process.GetProcessById(parentPid);
                if (parent.StartTime.ToUniversalTime().Ticks == expectedStartTicks)
                {
                    while (!parent.WaitForExit(2000))
                    {
                        if (!RecoveryService.WasActiveLastTime()) return 0;
#if FULL_DESKTOP
                        var now = Environment.TickCount64;
                        missed = CountMissedPulses(missed, pulse.WaitOne(0), now - lastCheck);
                        lastCheck = now;
                        // Keep monitoring process exit while the independent warning is open.
                        if (missed == 15 && warning.IsCompleted && RecoveryService.MatchesWatchdogParent(expectedGeneration, parentPid, expectedStartTicks))
                        {
                            CrashReporter.Write(new TimeoutException("主界面连续约 30 秒未响应。"), "watchdog-ui-stall");
                            warning = Task.Run(() => MessageBoxW(IntPtr.Zero,
                                "Focus Desk 已约 30 秒未响应。可先等待，若持续卡死，请按 Ctrl+Alt+Delete 打开任务管理器，结束 focus-desktop.exe。守护进程会尝试恢复桌面。请保留守护进程。",
                                "Focus Desk 恢复提示", 0x40000 | 0x30)); // MB_TOPMOST | MB_ICONWARNING
                        }
#endif
                    }
                }
            }
            catch (ArgumentException) { } // Parent already exited.
            catch (InvalidOperationException) { }

            // Explorer and profile locks can lag behind process termination. Never sleep
            // while holding either lease. Each attempt revalidates the original owner.
            string reason = "";
            foreach (var delay in new[] { 0, 200, 600, 1500, 3000, 6000 })
            {
                if (delay > 0) Thread.Sleep(delay);
                if (!RecoveryService.WasActiveLastTime()) return 0;
                if (!DesktopSessionCoordinator.TryAcquire(out var desktop, out reason)) continue;
                using var desktopLease = desktop;
                if (!ProfileUsageLease.TryAcquire(Paths.DataDir, out var profile, out reason)) continue;
                using var profileLease = profile;
                var current = RecoveryService.ReadSessionSnapshot();
                if (current == null) continue;
                if (!DesktopSessionRecoveryProtocol.Matches(current, expectedGeneration, parentPid, expectedStartTicks))
                    return 0; // Another instance already recovered or owns a different generation.

                reason = "任务栏或会话身份未确认";
                var cleaned = DesktopSessionRecoveryProtocol.TryRunWatchdogRecovery(
                    () => RecoveryService.TryGetRecoverableSession(out var session, out _) ? session : null,
                    expectedGeneration, parentPid, expectedStartTicks,
                    RecoveryService.IsProcessIdentityExited,
                    TaskbarService.Show,
                    session => RecoveryService.TryConfirmAppBarReleased(
                        session.ParentProcessId, session.ParentStartTicks, out reason),
                    session =>
                    {
                        if (RecoveryService.TryMarkCleanIfCurrent(session)) return true;
                        reason = "本次会话恢复记录未能更新";
                        return false;
                    });
                if (cleaned)
                {
                    App.SmokeLog($"watchdog recovered parent={parentPid}");
                    return 0;
                }
            }
            CrashReporter.Write(new InvalidOperationException($"自动恢复重试后仍未确认，记录已保留。{reason}"),
                "watchdog-recovery-incomplete");
            return 1;
        }
        catch (Exception ex)
        {
            CrashReporter.Write(ex, "watchdog-failed");
            return 1;
        }
    }
}
