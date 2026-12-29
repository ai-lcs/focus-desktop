using System.Runtime.InteropServices;

namespace focus_desktop.Services;

/// <summary>两个计时器共用一个单调时钟。宿主驱动 Tick，视图可随时重新读取快照。</summary>
public sealed class FocusSession
{
    private readonly Func<TimeSpan> _now;
    private TimeSpan _freeStart;
    private TimeSpan _accumulated;

    public FocusSession(TimeProvider? clock = null)
    {
        _now = clock == null ? InterruptTime : () => clock.GetElapsedTime(0, clock.GetTimestamp());
        Pomodoro = new PomodoroService(_now);
    }

    public PomodoroService Pomodoro { get; }
    public bool FreeStarted { get; private set; }
    public bool FreeRunning { get; private set; }
    public TimeSpan FreeElapsed => FreeRunning ? _accumulated + (_now() - _freeStart) : _accumulated;

    public void ToggleFree()
    {
        if (FreeRunning) _accumulated = FreeElapsed;
        else _freeStart = _now();
        FreeRunning = !FreeRunning;
        FreeStarted = true;
    }

    public void ResetFree()
    {
        FreeStarted = FreeRunning = false;
        _accumulated = TimeSpan.Zero;
    }

    public void Tick() => Pomodoro.OnSecond();

    public FocusSnapshot Snapshot() => new(FreeStarted, FreeRunning, FreeElapsed,
        Pomodoro.CurrentPhase, Pomodoro.IsRunning, Pomodoro.Remaining(), Pomodoro.CurrentPhaseMinutes,
        Pomodoro.WorkMinutes, Pomodoro.CompletedCycles, Pomodoro.ForcedWanted, Pomodoro.ForcedLocked,
        Pomodoro.BlocksExit);

    // Windows 中断时间单位为 100ns，包含睡眠/休眠，不受系统日期时间调整影响。
    private static TimeSpan InterruptTime()
    {
        QueryInterruptTime(out var ticks);
        return TimeSpan.FromTicks((long)ticks);
    }

    [DllImport("api-ms-win-core-realtime-l1-1-1.dll")]
    private static extern void QueryInterruptTime(out ulong interruptTime);
}

public readonly record struct FocusSnapshot(
    bool FreeStarted, bool FreeRunning, TimeSpan FreeElapsed,
    PomodoroService.Phase Phase, bool IsRunning, TimeSpan Remaining, int CurrentPhaseMinutes,
    int WorkMinutes, int CompletedCycles, bool ForcedWanted, bool ForcedLocked, bool BlocksExit);
