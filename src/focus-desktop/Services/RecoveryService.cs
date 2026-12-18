using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace focus_desktop.Services;

/// <summary>Persists the resources that a later process must verify before clearing recovery state.</summary>
public static class RecoveryService
{
    private sealed record SessionState(
        [property: JsonPropertyName("focus_mode_active")] bool FocusModeActive,
        [property: JsonPropertyName("appbar_expected")] bool? AppBarExpected = null,
        [property: JsonPropertyName("appbar_hwnd")] long? AppBarHwnd = null,
        [property: JsonPropertyName("parent_pid")] int? ParentPid = null,
        [property: JsonPropertyName("parent_start_ticks")] long? ParentStartTicks = null,
        [property: JsonPropertyName("monitor_device")] string? MonitorDevice = null,
        [property: JsonPropertyName("monitor_left")] int? MonitorLeft = null,
        [property: JsonPropertyName("monitor_top")] int? MonitorTop = null,
        [property: JsonPropertyName("monitor_right")] int? MonitorRight = null,
        [property: JsonPropertyName("monitor_bottom")] int? MonitorBottom = null,
        [property: JsonPropertyName("work_left")] int? WorkLeft = null,
        [property: JsonPropertyName("work_top")] int? WorkTop = null,
        [property: JsonPropertyName("work_right")] int? WorkRight = null,
        [property: JsonPropertyName("work_bottom")] int? WorkBottom = null,
        [property: JsonPropertyName("session_generation")] string? SessionGeneration = null,
        [property: JsonPropertyName("original_taskbar_state")] int? OriginalTaskbarState = null,
        [property: JsonPropertyName("desktop_change_started")] bool? DesktopChangeStarted = null,
        [property: JsonPropertyName("confirm_next_entry")] bool ConfirmNextEntry = false);

    internal static bool RequiresEntryConfirmation => ReadState()?.ConfirmNextEntry == true;

    internal static RecoverySessionSnapshot? ReadSessionSnapshot() =>
        ReadState() is { } state ? ToSnapshot(state) : null;

#if FULL_DESKTOP
    internal static bool MatchesWatchdogParent(string generation, int pid, long ticks) =>
        DesktopSessionRecoveryProtocol.Matches(ReadSessionSnapshot(), generation, pid, ticks);
#endif

    internal static string MarkActive(MonitorWorkAreaSnapshot? originalMonitor = null)
    {
        if (WasActiveLastTime())
            throw new InvalidOperationException("上次会话的恢复状态仍未确认，不能覆盖原恢复记录。");

        if (!TryGetCurrentProcessIdentity(out var processId, out var startTicks))
            throw new InvalidOperationException("无法取得 Focus Desk 主进程身份，不能创建恢复记录。");
        var generation = Guid.NewGuid().ToString("N");
        Paths.EnsureDirectories();
        var state = CreateState(true, appBarExpected: false, processId: processId, startTicks: startTicks,
            originalMonitor: originalMonitor, sessionGeneration: generation, taskbarState: TaskbarService.ReadShellState());
#if FULL_DESKTOP
        state = state with { DesktopChangeStarted = false };
#endif
        AtomicFile.WriteAllText(Paths.SessionStateFile, JsonSerializer.Serialize(state));
        return generation;
    }

#if FULL_DESKTOP
    // Persist intent before the first change to Explorer. Older records have no phase, so
    // recovery must assume their taskbar may already have been hidden.
    internal static bool TryBeginDesktopChange(string generation)
    {
        if (!DesktopSessionCoordinator.IsHeldByCurrentThread
            || !TryGetCurrentProcessIdentity(out var pid, out var ticks)
            || ReadState() is not { DesktopChangeStarted: false, AppBarExpected: false } state
            || !DesktopSessionRecoveryProtocol.Matches(ToSnapshot(state), generation, pid, ticks)) return false;
        return TryReplaceCurrent(state, state with { DesktopChangeStarted = true });
    }
#endif

    internal static bool TryRecordAppBarCandidate(IntPtr hwnd, MonitorWorkAreaSnapshot currentMonitor)
    {
        try
        {
            var state = ReadState();
            if (state?.FocusModeActive == true)
            {
                if (state.AppBarExpected == true
                    || !TryGetCurrentProcessIdentity(out var currentPid, out var currentStartTicks)
                    || state.ParentPid != currentPid || state.ParentStartTicks != currentStartTicks)
                    return false;
            }
            else if (state == null && WasActiveLastTime())
            {
                return false;
            }

            var originalMonitor = state is { FocusModeActive: true }
                ? ReadSnapshot(state)
                : currentMonitor;
            if (originalMonitor is not MonitorWorkAreaSnapshot monitorSnapshot) return false;
            if (!SameMonitor(monitorSnapshot, currentMonitor)
                || !TryGetCurrentProcessIdentity(out var processId, out var startTicks))
                return false;

            Paths.EnsureDirectories();
            AtomicFile.WriteAllText(Paths.SessionStateFile,
                JsonSerializer.Serialize(CreateState(
                    focusModeActive: true,
                    appBarExpected: true,
                    hwnd,
                    processId,
                    startTicks,
                    monitorSnapshot,
                    state?.SessionGeneration ?? Guid.NewGuid().ToString("N"),
                    state?.OriginalTaskbarState)));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Validates the recorded owner before a recovery path mutates the interactive desktop.</summary>
    /// <remarks>Markers from c0d6660 with complete PID/start-time data remain recoverable without a generation.</remarks>
    public static bool TryGetRecoverableSession(out RecoverySessionSnapshot? session, out string reason)
    {
        session = null;
        if (!WasActiveLastTime())
        {
            reason = "没有待恢复会话";
            return true;
        }

        var state = ReadState();
        if (state?.FocusModeActive != true || state.OriginalTaskbarState is < 0 or > 3)
        {
            reason = "恢复记录不可读或内容无效";
            return false;
        }

        var hasParentIdentity = state.ParentPid.HasValue || state.ParentStartTicks.HasValue;
        var hasNewMetadata = HasNewRecoveryMetadata(state) || state.SessionGeneration != null;
        if (hasParentIdentity || state.SessionGeneration != null)
        {
            if (state.ParentPid is not int parentPid
                || state.ParentStartTicks is not long parentStartTicks)
            {
                reason = "恢复记录包含不完整的主进程身份";
                return false;
            }

            if (state.SessionGeneration != null && string.IsNullOrWhiteSpace(state.SessionGeneration))
            {
                reason = "恢复记录包含无效的 session generation";
                return false;
            }

            var isCurrentOwner = TryGetCurrentProcessIdentity(out var currentPid, out var currentStartTicks)
                && parentPid == currentPid && parentStartTicks == currentStartTicks;
            if (!isCurrentOwner && !IsProcessIdentityExited(parentPid, parentStartTicks))
            {
                reason = "恢复记录中的主进程仍存活，或其身份无法核验";
                return false;
            }
        }
        else if (hasNewMetadata)
        {
            reason = "旧版恢复记录包含部分新版元数据，拒绝在所有权不明时更改桌面";
            return false;
        }

        if (state.DesktopChangeStarted == false && (state.AppBarExpected != false
            || !hasParentIdentity || string.IsNullOrWhiteSpace(state.SessionGeneration)))
        {
            reason = "接管准备记录与窗口或进程信息不一致";
            return false;
        }
        if (state.AppBarExpected == true
            && (state.AppBarHwnd is null || ReadSnapshot(state) is null))
        {
            reason = "恢复记录的 AppBar 元数据不完整";
            return false;
        }
        if (state.AppBarExpected == false && hasParentIdentity
            && !CanConfirmNoAppBarRecovery(state.AppBarHwnd.HasValue,
                state.ParentPid is int && state.ParentStartTicks is long))
        {
            reason = "恢复记录声明无 AppBar，但身份或 HWND 字段不一致";
            return false;
        }

        session = ToSnapshot(state);
        reason = "恢复记录及主进程身份已核验";
        return true;
    }

    /// <summary>Rechecks the exact marker read before taskbar restoration, then verifies AppBar release.</summary>
    public static bool TryConfirmRecovery(bool taskbarRestored, RecoverySessionSnapshot? expectedSession,
        out string reason)
    {
        if (!taskbarRestored)
        {
            reason = "任务栏恢复未确认";
            return false;
        }

        if (expectedSession == null)
        {
            reason = "没有待恢复会话";
            return !WasActiveLastTime();
        }

        if (!MatchesCurrentSession(expectedSession))
        {
            reason = "会话 generation 或主进程身份在恢复期间发生变化";
            return false;
        }

        var isCurrentOwner = TryGetCurrentProcessIdentity(out var currentPid, out var currentStartTicks)
            && expectedSession.ParentProcessId == currentPid
            && expectedSession.ParentStartTicks == currentStartTicks;
        var confirmed = isCurrentOwner
            ? TryConfirmOwnedAppBarReleased(out reason)
            : TryConfirmAppBarReleased(expectedSession.ParentProcessId,
                expectedSession.ParentStartTicks, out reason);
        return confirmed && MatchesCurrentSession(expectedSession);
    }

    /// <summary>Conditionally clears only the active marker whose identity was just confirmed.</summary>
    public static bool TryMarkCleanIfCurrent(RecoverySessionSnapshot? expectedSession) =>
        TryMarkCleanIfCurrent(expectedSession, confirmNextEntry: true);

    internal static bool TryMarkCleanIfCurrent(RecoverySessionSnapshot? expectedSession, bool confirmNextEntry)
    {
        if (!DesktopSessionCoordinator.IsHeldByCurrentThread) return false;
        if (expectedSession == null) return !WasActiveLastTime();

        var current = ReadState();
        if (!Matches(current, expectedSession)) return false;

        return TryReplaceCurrent(current!, CreateState(false, appBarExpected: false,
            sessionGeneration: current!.SessionGeneration) with { ConfirmNextEntry = confirmNextEntry });
    }

    private static bool TryReplaceCurrent(SessionState expected, SessionState next)
    {
        for (var attempt = 0; ; attempt++)
        {
            var current = ReadState();
            if (current == null && attempt < 3)
            {
                Thread.Sleep(40 << attempt);
                continue;
            }
            if (current != expected) return false;
            try
            {
                AtomicFile.WriteAllText(Paths.SessionStateFile, JsonSerializer.Serialize(next));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 3) return false;
                Thread.Sleep(40 << attempt);
            }
        }
    }

    public static bool WasActiveLastTime()
    {
        try
        {
            using var stream = new FileStream(Paths.SessionStateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            // Only an explicit false is a clean marker. Never overwrite an unknown schema.
            return document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("focus_mode_active", out var active)
                || active.ValueKind != JsonValueKind.False;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch
        {
            // 状态损坏/不可读时保守恢复；不能据此清除恢复标志。
            return true;
        }
    }

    public static bool TryConfirmAppBarReleased(int? expectedParentPid, long? expectedParentStartTicks,
        out string reason)
    {
        if (!WasActiveLastTime())
        {
            reason = "没有待恢复会话";
            return true;
        }

        var state = ReadState();
        if (state == null)
        {
            reason = "恢复记录不可读";
            return false;
        }

        if (expectedParentPid.HasValue && state.ParentPid.HasValue
            && expectedParentPid.Value != state.ParentPid.Value
            || expectedParentStartTicks.HasValue && state.ParentStartTicks.HasValue
            && expectedParentStartTicks.Value != state.ParentStartTicks.Value)
        {
            reason = "看门狗身份与恢复记录不匹配";
            return false;
        }

        var hasNewRecoveryMetadata = HasNewRecoveryMetadata(state);
        if (state.AppBarExpected is null
            && !CanUseLegacyTaskbarRecovery(state.AppBarExpected, hasNewRecoveryMetadata))
        {
            reason = "AppBar 恢复标志缺失但记录含有新版元数据，拒绝按旧版规则清理";
            return false;
        }

        // Missing AppBar fields means a legacy marker. Explicit false means this session did not register an AppBar.
        if (state.AppBarExpected != true)
        {
            if (state.AppBarExpected == false
                && !CanConfirmNoAppBarRecovery(state.AppBarHwnd.HasValue,
                    state.ParentPid is int && state.ParentStartTicks is long))
            {
                reason = "未注册 AppBar 的恢复记录包含冲突 HWND 或缺少主进程身份";
                return false;
            }

            if (state.ParentPid is int taskParentPid && state.ParentStartTicks is long taskParentStartTicks
                && !IsProcessIdentityExited(taskParentPid, taskParentStartTicks))
            {
                reason = "记录中的 Focus Desk 主进程仍在运行";
                return false;
            }

            reason = state.AppBarExpected == false
                ? "该会话未注册 AppBar，任务栏恢复已足够"
                : "旧版会话未记录 AppBar，按旧恢复规则处理";
            return true;
        }

        var snapshot = ReadSnapshot(state);
        if (snapshot is not MonitorWorkAreaSnapshot monitorSnapshot || state.AppBarHwnd is not long hwnd
            || state.ParentPid is not int parentPid || state.ParentStartTicks is not long parentStartTicks)
        {
            reason = "AppBar 恢复元数据不完整";
            return false;
        }

        var parentExited = IsProcessIdentityExited(parentPid, parentStartTicks);
        var hwndDestroyed = parentExited && AppBarWindowService.IsOriginalWindowDestroyed(
            new IntPtr(hwnd), parentPid, parentStartTicks);
        var workAreaMatches = hwndDestroyed && ConfirmWorkArea(monitorSnapshot);
        if (!CanConfirmAppBarReleased(parentExited, hwndDestroyed, workAreaMatches))
        {
            reason = $"AppBar 尚未确认释放：父进程已退出={parentExited}，原窗口已销毁={hwndDestroyed}，工作区已还原={workAreaMatches}";
            if (hwndDestroyed) reason += "。" + AppBarWindowService.WorkAreaMismatch(monitorSnapshot);
            return false;
        }

        reason = "原 AppBar 窗口已销毁且显示器工作区已恢复";
        return true;
    }

    /// <summary>Confirms resources released by this still-running owner after Dock.Close and Taskbar.Show.</summary>
    internal static bool TryConfirmOwnedAppBarReleased(out string reason)
    {
        if (!WasActiveLastTime())
        {
            reason = "没有待恢复会话";
            return true;
        }

        var state = ReadState();
        if (state == null || !TryGetCurrentProcessIdentity(out var processId, out var startTicks)
            || state.ParentPid != processId || state.ParentStartTicks != startTicks)
        {
            reason = "当前进程与恢复记录中的会话身份不匹配";
            return false;
        }

        if (state.AppBarExpected is null
            && !CanUseLegacyTaskbarRecovery(state.AppBarExpected, HasNewRecoveryMetadata(state)))
        {
            reason = "AppBar 恢复标志缺失但记录含有新版元数据，拒绝按旧版规则清理";
            return false;
        }

        if (state.AppBarExpected == false
            && !CanConfirmNoAppBarRecovery(state.AppBarHwnd.HasValue,
                state.ParentPid is int && state.ParentStartTicks is long))
        {
            reason = "未注册 AppBar 的恢复记录包含冲突 HWND 或缺少主进程身份";
            return false;
        }

        // The caller owns this session and has already confirmed the Dock close. No AppBar was recorded
        // when registration never began; registered AppBars still require native release evidence.
        if (state.AppBarExpected != true)
        {
            reason = "本进程已确认没有待释放的 AppBar";
            return true;
        }

        var snapshot = ReadSnapshot(state);
        if (snapshot is not MonitorWorkAreaSnapshot monitorSnapshot || state.AppBarHwnd is not long hwnd)
        {
            reason = "AppBar 恢复元数据不完整";
            return false;
        }

        var hwndDestroyed = AppBarWindowService.IsOriginalWindowDestroyed(
            new IntPtr(hwnd), processId, startTicks);
        var workAreaMatches = hwndDestroyed && ConfirmWorkArea(monitorSnapshot);
        if (!CanConfirmOwnedAppBarReleased(true, hwndDestroyed, workAreaMatches))
        {
            reason = $"AppBar 尚未确认释放：原窗口已销毁={hwndDestroyed}，工作区已还原={workAreaMatches}";
            if (hwndDestroyed) reason += "。" + AppBarWindowService.WorkAreaMismatch(monitorSnapshot);
            return false;
        }

        reason = "本进程原 AppBar 窗口已销毁且显示器工作区已恢复";
        return true;
    }

    private static bool ConfirmWorkArea(MonitorWorkAreaSnapshot monitor)
    {
        // Explorer updates the work area asynchronously after both bars have closed.
        // TryRestoreWorkArea only repairs our bottom expansion on the same monitor.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) Thread.Sleep(100 * attempt);
            if (AppBarWindowService.TryRestoreWorkArea(monitor)) return true;
        }
        return false;
    }

    internal static bool CanConfirmAppBarReleased(bool parentExited, bool hwndDestroyed,
        bool workAreaMatchesOriginal) => parentExited && hwndDestroyed && workAreaMatchesOriginal;

    internal static bool CanConfirmOwnedAppBarReleased(bool ownerMatches, bool hwndDestroyed,
        bool workAreaMatchesOriginal) => ownerMatches && hwndDestroyed && workAreaMatchesOriginal;

    internal static bool CanUseLegacyTaskbarRecovery(bool? appBarExpected, bool hasNewMetadata) =>
        appBarExpected is null && !hasNewMetadata;

    internal static bool CanConfirmNoAppBarRecovery(bool appBarHwndPresent, bool parentIdentityComplete) =>
        !appBarHwndPresent && parentIdentityComplete;

    private static SessionState? ReadState()
    {
        try
        {
            using var stream = new FileStream(Paths.SessionStateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<SessionState>(stream);
        }
        catch { return null; }
    }

    private static SessionState CreateState(bool focusModeActive, bool appBarExpected,
        IntPtr hwnd = default, int? processId = null, long? startTicks = null,
        MonitorWorkAreaSnapshot? originalMonitor = null, string? sessionGeneration = null, int? taskbarState = null)
    {
        var snapshot = originalMonitor;
        return new SessionState(
            focusModeActive,
            appBarExpected,
            hwnd == IntPtr.Zero ? null : hwnd.ToInt64(),
            processId,
            startTicks,
            snapshot?.Device,
            snapshot?.MonitorBounds.Left,
            snapshot?.MonitorBounds.Top,
            snapshot?.MonitorBounds.Right,
            snapshot?.MonitorBounds.Bottom,
            snapshot?.WorkArea.Left,
            snapshot?.WorkArea.Top,
            snapshot?.WorkArea.Right,
            snapshot?.WorkArea.Bottom,
            sessionGeneration, taskbarState);
    }

    internal static bool TryReadOriginalTaskbarState(out int? shellState, out bool needsRestore)
    {
        shellState = null;
        needsRestore = false;
        if (!DesktopSessionCoordinator.IsHeldByCurrentThread
            || !TryGetRecoverableSession(out var session, out _)) return false;
        if (session == null) return true;
        var state = ReadState();
        if (!Matches(state, session)) return false;
        needsRestore = state!.DesktopChangeStarted != false;
        shellState = state.OriginalTaskbarState;
        return shellState is null or (>= 0 and <= 3);
    }

    private static RecoverySessionSnapshot ToSnapshot(SessionState state) =>
        new(state.FocusModeActive, state.SessionGeneration, state.ParentPid, state.ParentStartTicks);

    private static bool MatchesCurrentSession(RecoverySessionSnapshot expected) =>
        Matches(ReadState(), expected);

    private static bool Matches(SessionState? state, RecoverySessionSnapshot expected) =>
        state is { FocusModeActive: true }
        && string.Equals(state.SessionGeneration, expected.Generation, StringComparison.Ordinal)
        && state.ParentPid == expected.ParentProcessId
        && state.ParentStartTicks == expected.ParentStartTicks;

    private static MonitorWorkAreaSnapshot? ReadSnapshot(SessionState state)
    {
        if (string.IsNullOrWhiteSpace(state.MonitorDevice)
            || state.MonitorLeft is not int monitorLeft || state.MonitorTop is not int monitorTop
            || state.MonitorRight is not int monitorRight || state.MonitorBottom is not int monitorBottom
            || state.WorkLeft is not int workLeft || state.WorkTop is not int workTop
            || state.WorkRight is not int workRight || state.WorkBottom is not int workBottom)
            return null;

        return new MonitorWorkAreaSnapshot(
            state.MonitorDevice,
            new DesktopRect(monitorLeft, monitorTop, monitorRight, monitorBottom),
            new DesktopRect(workLeft, workTop, workRight, workBottom));
    }

    private static bool HasNewRecoveryMetadata(SessionState state) =>
        state.AppBarExpected.HasValue || state.AppBarHwnd.HasValue
        || state.ParentPid.HasValue || state.ParentStartTicks.HasValue
        || state.MonitorDevice != null || state.MonitorLeft.HasValue || state.MonitorTop.HasValue
        || state.MonitorRight.HasValue || state.MonitorBottom.HasValue
        || state.WorkLeft.HasValue || state.WorkTop.HasValue
        || state.WorkRight.HasValue || state.WorkBottom.HasValue;

    private static bool SameMonitor(MonitorWorkAreaSnapshot left, MonitorWorkAreaSnapshot right) =>
        string.Equals(left.Device, right.Device, StringComparison.OrdinalIgnoreCase)
        && left.MonitorBounds == right.MonitorBounds;

    private static bool TryGetCurrentProcessIdentity(out int processId, out long startTicks)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            processId = process.Id;
            startTicks = process.StartTime.ToUniversalTime().Ticks;
            return true;
        }
        catch
        {
            processId = 0;
            startTicks = 0;
            return false;
        }
    }

    internal static bool IsProcessIdentityExited(int processId, long expectedStartTicks)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.HasExited) return true;
            return process.StartTime.ToUniversalTime().Ticks != expectedStartTicks;
        }
        catch (ArgumentException) { return true; }
        catch { return false; }
    }
}
