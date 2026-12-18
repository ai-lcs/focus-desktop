namespace focus_desktop.Services;

/// <summary>Coordinates focus lock, Dock lifetime, and Windows recovery.</summary>
public sealed class FocusModeService
{
    private readonly KeyboardGuardService _keyboard = new();
    private MainWindow? _mainWindow;
    private IReadOnlyList<ExternalAppEntry> _dockEntries = Array.Empty<ExternalAppEntry>();
    private DockWindow? _dock;
    private bool _registerAppBarWhenActive;
    private bool _dockReleaseConfirmed = true;
    private string? _sessionGeneration;
    private bool _entering;

#if FULL_DESKTOP
    private bool HasNavigation => _mainWindow != null;
    private bool _desktopTouched;
    private bool _entryCancelled;
#else
    private bool HasNavigation => _dockEntries.Count > 0;
#endif

    public bool IsActive { get; private set; }
    public bool HasRecoveryResponsibility => IsActive || _dock != null || _sessionGeneration != null
        || RecoveryService.WasActiveLastTime();
    public bool IsExternalWindowForeground => _dock?.IsExternalWindowForeground == true;

    public void ConfigureDock(MainWindow mainWindow, IEnumerable<ExternalAppEntry> entries, bool registerAppBarWhenActive)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        ArgumentNullException.ThrowIfNull(entries);
        _mainWindow = mainWindow;
        _dockEntries = entries.OrderBy(entry => entry.Order).ToArray();
        _registerAppBarWhenActive = registerAppBarWhenActive;
        if (!HasNavigation) ReleaseDock();
    }

    public void RefreshDockSettings(IEnumerable<ExternalAppEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _dockEntries = entries.OrderBy(entry => entry.Order).ToArray();
        if (!HasNavigation)
        {
            ReleaseDock();
            return;
        }

        if (IsActive && !StartDock(_registerAppBarWhenActive)) Recover();
    }

    public bool ShowDevelopmentDock(bool registerAppBar)
    {
        if (StartDock(registerAppBar)) return true;
        Recover();
        _mainWindow?.ReturnToFocusDesk();
        return false;
    }

    internal bool TryGetAppBarLayout(out AppBarLayout layout)
    {
        if (_dock != null && _dock.TryGetAppBarLayout(out layout)) return true;
        layout = default;
        return false;
    }

    /// <summary>Enters focus mode: preserve recovery marker until every owned system change is released.</summary>
    public async Task EnterAsync()
    {
        if (IsActive || _entering) return;
#if FULL_DESKTOP
        if (HasRecoveryResponsibility)
            throw new InvalidOperationException("桌面恢复尚未确认，不能重新进入专注。");
        _entryCancelled = false;
#endif
        if (!DesktopSessionCoordinator.IsHeldByCurrentThread)
            throw new InvalidOperationException("当前线程未持有 Focus Desk 会话协调锁，不能进入专注模式。");
        _entering = true;
        try
        {
            MonitorWorkAreaSnapshot? originalMonitor = null;
            if (_registerAppBarWhenActive)
            {
                if (_mainWindow == null || !AppBarWindowService.TryCaptureMonitorSnapshot(_mainWindow, out var snapshot))
                    throw new InvalidOperationException("无法读取 Dock 显示器的原工作区，已取消专注模式。");
                originalMonitor = snapshot;
            }

            var generation = RecoveryService.MarkActive(originalMonitor);
            _sessionGeneration = generation;
#if FULL_DESKTOP
            await WatchdogService.LaunchConfirmedAsync(generation, () =>
            {
                // Entry checks the process again before committing. After that, fail open.
                if (!IsActive || _sessionGeneration != generation) return;
                Recover();
                _mainWindow!.ReturnToFocusDesk();
                _mainWindow.ReportFocusRecoveryError("桌面恢复进程意外退出。");
            });
            if (_entryCancelled || _sessionGeneration != generation) return;
#else
            WatchdogService.Launch(generation);
#endif
            if (HasNavigation && _dock == null && _mainWindow != null)
            {
                _dock = new DockWindow(_mainWindow, this, _dockEntries, _keyboard, fullScreen: true);
                _dockReleaseConfirmed = false;
                await _dock.CaptureCurrentPlacementsAsync();
#if FULL_DESKTOP
                if (_entryCancelled) return;
#endif
                if (_sessionGeneration != generation) return;
            }
#if FULL_DESKTOP
            if (!WatchdogService.IsRunning || _mainWindow?.CanEnterDesktop != true)
                throw new InvalidOperationException("首页、退出入口或恢复进程不可用，已取消进入专注。");
            if (!RecoveryService.TryBeginDesktopChange(generation))
                throw new InvalidOperationException("无法确认桌面恢复记录，已取消进入专注。");
            _desktopTouched = true;
#endif
            if (!TaskbarService.Hide(releaseReservation: HasNavigation))
                throw new InvalidOperationException("任务栏隐藏操作未能确认，已取消专注模式。");
            if (HasNavigation) await Task.Delay(120);
#if FULL_DESKTOP
            if (_entryCancelled || !WatchdogService.IsRunning)
                throw new InvalidOperationException("桌面接管已取消或恢复进程已退出。");
#endif
            if (_sessionGeneration != generation) return;
#if !FULL_DESKTOP
            _keyboard.Install();
#endif
            if (!StartDock(_registerAppBarWhenActive))
                throw new InvalidOperationException("Dock 无法注册为 Windows 桌面栏，已回滚专注模式。");
            if (HasNavigation && _registerAppBarWhenActive
                && (_mainWindow == null || !TryGetAppBarLayout(out var layout)
                    || !AppBarWindowService.ExpandFocusWorkArea(_mainWindow, layout.WorkArea)))
                throw new InvalidOperationException("完整工作区未能设置，已取消专注模式。");
#if FULL_DESKTOP
            if (_entryCancelled || !WatchdogService.IsRunning || _mainWindow?.CanEnterDesktop != true)
                throw new InvalidOperationException("常驻导航或恢复进程未就绪。");
            _keyboard.Install();
#endif
            IsActive = true;
        }
        catch
        {
            Recover();
            throw;
        }
        finally { _entering = false; }
    }

    public void Exit()
    {
        if (!IsActive && !_entering && _dock == null) return;
#if FULL_DESKTOP
        if (_desktopTouched && _mainWindow != null) WindowTransitions.SetVisible(_mainWindow, false);
        Recover(normalExit: IsActive);
#else
        if (_mainWindow != null) WindowTransitions.SetVisible(_mainWindow, false);
        IsActive = false;
        _keyboard.Uninstall();
        var dockReleased = ReleaseDock();
        var sessionReadable = RecoveryService.TryGetRecoverableSession(out var session, out _);
        var taskbarRestored = sessionReadable && TaskbarService.Show();
        var recoveryConfirmed = taskbarRestored
            && RecoveryService.TryConfirmRecovery(taskbarRestored, session, out _);
        CompleteRecovery(taskbarRestored && recoveryConfirmed, dockReleased, session,
            "focus-exit-recovery-uncertain");
#endif
    }

    public void Recover() => Recover(normalExit: false);

    private void Recover(bool normalExit)
    {
#if FULL_DESKTOP
        _entryCancelled = true;
        try { RecoverDesktop(normalExit); }
        finally { _mainWindow?.CurrentSession.Pomodoro.RecoverToPreview(); }
#else
        RecoverDesktop();
#endif
    }

    private void RecoverDesktop(bool normalExit = false)
    {
        IsActive = false;
        try { _keyboard.Uninstall(); } catch { }
        var hasOwnedDock = _dock != null;
        var dockReleased = hasOwnedDock ? ReleaseDock() : _dockReleaseConfirmed;
        var sessionReadable = RecoveryService.TryGetRecoverableSession(out var session, out _);
#if FULL_DESKTOP
        // A failed handshake must not touch the shell. A previous process still needs recovery.
        if (_sessionGeneration != null && !_desktopTouched)
        {
            if (sessionReadable && session?.Generation == _sessionGeneration)
                CompleteRecovery(true, dockReleased, session, "before-desktop");
            return;
        }
        if (!sessionReadable || session == null
            || (_sessionGeneration != null && session.Generation != _sessionGeneration)) return;
#endif
        var taskbarRestored = false;
        try { taskbarRestored = sessionReadable && TaskbarService.Show(); } catch { }
        var recoveryConfirmed = taskbarRestored
            && RecoveryService.TryConfirmRecovery(taskbarRestored, session, out _);
        try
        {
            CompleteRecovery(taskbarRestored && recoveryConfirmed, dockReleased, session,
                "focus-recovery-uncertain", normalExit);
        }
        catch { }
    }

    public void ExitIfActive()
    {
        if (IsActive || _dock != null) Exit();
        else Recover();
    }

    public static bool CanMarkRecoveryClean(bool taskbarRestored, bool dockReleased) =>
        taskbarRestored && dockReleased;

    private bool StartDock(bool registerAppBar)
    {
        if (!HasNavigation) return true;
#if FULL_DESKTOP
        if (_dock != null) return !_dock.IsClosed && (_dock.IsNavigationShown || _dock.TryShowDock(registerAppBar));
#else
        if (_dock != null) return !_dock.IsClosed && (_dock.IsVisible || _dock.TryShowDock(registerAppBar));
#endif
        if (_mainWindow == null) return false;

        try
        {
            if (registerAppBar) _mainWindow.PrepareForAppBarDock();
            var dock = new DockWindow(_mainWindow, this, _dockEntries, _keyboard,
                fullScreen: _sessionGeneration != null);
            _dock = dock;
            _dockReleaseConfirmed = false;
            if (!dock.TryShowDock(registerAppBar)) return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool ReleaseDock()
    {
        var dock = _dock;
        if (dock == null) return _dockReleaseConfirmed;

        bool appBarReleased;
        try { appBarReleased = dock.ReleaseAppBar(); } catch { appBarReleased = false; }
        if (!appBarReleased) return false;

        if (!dock.IsClosed)
        {
            try { dock.Close(); } catch { }
        }

        _dockReleaseConfirmed = dock.IsClosed && dock.IsAppBarReleased;
        if (_dockReleaseConfirmed)
        {
            _dock = null;
        }
        return _dockReleaseConfirmed;
    }

    private void CompleteRecovery(bool taskbarRestored, bool dockReleased,
        RecoverySessionSnapshot? session, string source, bool normalExit = false)
    {
        if (!_keyboard.IsInstalled && CanMarkRecoveryClean(taskbarRestored, dockReleased)
            && RecoveryService.TryMarkCleanIfCurrent(session, confirmNextEntry: !normalExit))
        {
#if FULL_DESKTOP
            _desktopTouched = false;
#endif
            _sessionGeneration = null;
            WatchdogService.Stop();
            return;
        }

        CrashReporter.Write(new InvalidOperationException(
            $"恢复状态未确认：任务栏={taskbarRestored}，Dock/AppBar={dockReleased}，键盘钩子释放={!_keyboard.IsInstalled}；保留恢复标记。"), source);
    }
}
