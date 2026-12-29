namespace focus_desktop.Services;

/// <summary>番茄钟状态机。开始时固定本段时长，休眠唤醒只推进一段。</summary>
public sealed class PomodoroService
{
    private readonly Func<TimeSpan> _now;
    private TimeSpan _deadline;
    private TimeSpan _pausedRemaining;
    private bool _preview;

    internal PomodoroService(Func<TimeSpan> now) => _now = now;

    public int WorkMinutes { get; private set; } = 25;
    public int ShortBreakMinutes { get; private set; } = 5;
    public int LongBreakMinutes { get; private set; } = 15;
    public int CyclesUntilLong { get; private set; } = 4;

    public enum Phase { Idle, Work, ShortBreak, LongBreak }

    public Phase CurrentPhase { get; private set; }
    public int CompletedCycles { get; private set; }
    public int CurrentPhaseMinutes { get; private set; }
    public bool IsRunning { get; private set; }
    public bool ForcedWanted { get; private set; }
    public bool ForcedLocked => ForcedWanted && CurrentPhase == Phase.Work;
    public bool BlocksExit => ForcedLocked && !_preview;

    public event Action? Changed;
    public event Action? Tick;
    public event Action? WorkCompleted;

    public void LoadConfig(AppSettings cfg)
    {
        if (ForcedLocked) return;
        if (!ForcedWanted && cfg.PomodoroWorkMinutes is int w and > 0 and <= 180) WorkMinutes = w;
        if (cfg.PomodoroShortBreakMinutes is int s and > 0 and <= 60) ShortBreakMinutes = s;
        if (cfg.PomodoroLongBreakMinutes is int l and > 0 and <= 120) LongBreakMinutes = l;
        if (cfg.PomodoroCyclesUntilLong is int c and > 0 and <= 12) CyclesUntilLong = c;
        Changed?.Invoke();
    }

    public void SetPreviewMode(bool preview)
    {
        if (_preview == preview || BlocksExit) return;
        _preview = preview;
        if (!preview && ForcedWanted)
        {
            ForcedWanted = false;
            Reset();
        }
    }

    internal void RecoverToPreview()
    {
        _preview = true;
        var cancel = ForcedWanted;
        ForcedWanted = false;
        if (cancel) SetIdle();
        ForcedFocus.Release();
        if (cancel) Changed?.Invoke();
    }

    public void SetMode(int minutes)
    {
        if (IsRunning || minutes is < 1 or > 180) return;
        WorkMinutes = minutes;
        Reset();
    }

    public void ToggleForcedFocus()
    {
        if (ForcedLocked) return;
        ForcedWanted = !ForcedWanted;
        if (ForcedWanted) WorkMinutes = 30;
        Reset();
    }

    public void Start()
    {
        if (CurrentPhase == Phase.Idle) BeginPhase(Phase.Work);
        else Resume();
    }

    public void Pause()
    {
        if (!IsRunning || ForcedLocked) return;
        _pausedRemaining = Remaining();
        if (_pausedRemaining == TimeSpan.Zero) { AdvancePhase(); return; }
        IsRunning = false;
        Changed?.Invoke();
    }

    public void Resume()
    {
        if (IsRunning || CurrentPhase == Phase.Idle) return;
        _deadline = _now() + _pausedRemaining;
        IsRunning = true;
        Changed?.Invoke();
    }

    public void Reset()
    {
        if (ForcedLocked) return;
        SetIdle();
        Changed?.Invoke();
    }

    private void SetIdle()
    {
        CurrentPhase = Phase.Idle;
        CurrentPhaseMinutes = CompletedCycles = 0;
        IsRunning = false;
        _deadline = _pausedRemaining = TimeSpan.Zero;
    }

    public void Skip()
    {
        if (CurrentPhase != Phase.Idle && !ForcedLocked) AdvancePhase();
    }

    public TimeSpan Remaining()
    {
        if (!IsRunning) return _pausedRemaining;
        var remaining = _deadline - _now();
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private void BeginPhase(Phase phase)
    {
        var release = BlocksExit;
        if (phase != Phase.Work) ForcedWanted = false;
        CurrentPhase = phase;
        CurrentPhaseMinutes = phase switch
        {
            Phase.Work => WorkMinutes,
            Phase.ShortBreak => ShortBreakMinutes,
            _ => LongBreakMinutes,
        };
        _deadline = _now() + TimeSpan.FromMinutes(CurrentPhaseMinutes);
        IsRunning = true;
        if (BlocksExit) ForcedFocus.Enable(true);
        else if (release) ForcedFocus.Release();
        Changed?.Invoke();
    }

    public void OnSecond()
    {
        if (!IsRunning) return;
        if (Remaining() == TimeSpan.Zero) AdvancePhase();
        else Tick?.Invoke();
    }

    private void AdvancePhase()
    {
        if (CurrentPhase != Phase.Work)
        {
            BeginPhase(Phase.Work);
            return;
        }
        CompletedCycles++;
        BeginPhase(CompletedCycles % CyclesUntilLong == 0 ? Phase.LongBreak : Phase.ShortBreak);
        WorkCompleted?.Invoke();
    }
}
