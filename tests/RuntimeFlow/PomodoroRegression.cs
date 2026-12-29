using System.Reflection;
using System.Windows;
using focus_desktop;
using focus_desktop.Services;
using Button = System.Windows.Controls.Button;

internal static class PomodoroRegression
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private sealed class TestClock : TimeProvider
    {
        public TimeSpan Elapsed;
        public TimeSpan WallOffset;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + Elapsed + WallOffset;
    }

    internal static int Run()
    {
        try
        {
            foreach (var preview in new[] { false, true })
            foreach (var longBreak in new[] { false, true })
                CheckCycle(preview, longBreak);
            CheckSession();
            CheckExitDialog();
            Console.WriteLine("PASS four Forced Focus scenarios and independent session timing");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally { ForcedFocus.Release(); }
    }

    private static void CheckCycle(bool preview, bool longBreak)
    {
        var clock = new TestClock();
        var session = new FocusSession(clock);
        var reminders = 0;
        session.Pomodoro.WorkCompleted += () => reminders++;
        var control = new PomodoroControl(session);
        var service = session.Pomodoro;
        T Field<T>(string name) => (T)typeof(PomodoroControl).GetField(name, Private)!.GetValue(control)!;
        var pause = Field<Button>("_btnPause");
        var toggle = Field<Button>("_forcedToggle");
        var reset = Field<Button>("_btnReset");
        var modes = Field<Dictionary<int, Button>>("_modeBtns");
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Check(bool condition, string message)
        {
            if (!condition) throw new Exception($"preview={preview}, longBreak={longBreak}: {message}");
        }

        control.SetPreviewMode(preview);
        control.LoadConfig(new AppSettings { PomodoroCyclesUntilLong = longBreak ? 1 : 4 });
        Click(toggle);
        Check(service.WorkMinutes == 30 && service.ForcedWanted && !ForcedFocus.Active, "selection must not block exit");
        service.Skip();
        service.Resume();
        Check(service.CurrentPhase == PomodoroService.Phase.Idle && !ForcedFocus.Active, "only explicit start can lock");
        Click(toggle);
        Check(!service.ForcedWanted && !ForcedFocus.Active, "selection must be cancellable");
        Click(toggle);
        Click(modes[15]);
        Check(service.WorkMinutes == 15 && !ForcedFocus.Active, "duration adjustable before Start");
        Click(Field<Button>("_btnStart"));
        Check(ForcedFocus.Active == !preview && !ForcedFocus.BlocksExitInput(true), "exit enforcement only after formal start");
        Check(!pause.IsEnabled && pause.Opacity < 1 && !reset.IsEnabled && !toggle.IsEnabled &&
              !modes[25].IsEnabled, "controls disabled during Forced Focus work");
        Click(pause);
        Click(toggle);
        Click(reset);
        Click(modes[25]);
        service.Skip();
        control.LoadConfig(new AppSettings { PomodoroWorkMinutes = 1, PomodoroShortBreakMinutes = 1, PomodoroCyclesUntilLong = longBreak ? 4 : 1 });
        Check(service.IsRunning && service.ForcedLocked && service.WorkMinutes == 15, "commands and settings cannot bypass lock");
        clock.Elapsed += TimeSpan.FromMinutes(15) - TimeSpan.FromTicks(1);
        session.Tick();
        Check(service.ForcedLocked && ForcedFocus.Active == !preview && reminders == 0, "lock holds until deadline");
        clock.Elapsed += TimeSpan.FromTicks(1);
        if (longBreak) clock.Elapsed += TimeSpan.FromHours(8);
        session.Tick();
        session.Tick();
        Check(service.CurrentPhase == (longBreak ? PomodoroService.Phase.LongBreak : PomodoroService.Phase.ShortBreak), "work must advance to the expected break");
        Check(!ForcedFocus.Active && !service.ForcedWanted && reminders == 1, "release and remind exactly once");
        Check(service.Remaining().TotalMinutes == (longBreak ? 15 : 5), "full break even after sleep and blocked settings change");
        Check(pause.IsEnabled && pause.Opacity == 1 && reset.IsEnabled && toggle.IsEnabled, "controls enabled after Forced Focus completes");
        Click(pause);
        Check(!service.IsRunning && (string)pause.Content == "继续", "break must pause through the button");
        Click(pause);
        Check(service.IsRunning && (string)pause.Content == "暂停", "break must resume through the button");

        service.Skip();
        Check(service.CurrentPhase == PomodoroService.Phase.Work && pause.IsEnabled, "next ordinary work must allow pause");
        Click(pause);
        Check(!service.IsRunning, "next ordinary work must pause through the button");
        Click(pause);
        Check(service.IsRunning, "next ordinary work must resume through the button");
        Click(reset);
        Check(!service.IsRunning && !service.ForcedLocked, "ordinary reset");
        Console.WriteLine($"PASS preview={preview}, longBreak={longBreak}: selection, lock, completion, break and work pause/resume");
    }

    private static void CheckExitDialog()
    {
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources["NavBtn"] = new Style(typeof(Button));
        var clock = new TestClock();
        var session = new FocusSession(clock);
        session.Pomodoro.ToggleForcedFocus();
        session.Pomodoro.Start();
        var dialog = new ExitWindow("test");
        try
        {
            // Exercise the loaded subscription without opening a real window.
            dialog.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var input = (System.Windows.Controls.TextBox)dialog.FindName("InputBox");
            if (input.IsEnabled) throw new Exception("exit input must be disabled during work");
            input.Text = "test";
            typeof(ExitWindow).GetMethod("TryConfirm", Private)!.Invoke(dialog, null);
            clock.Elapsed += TimeSpan.FromMinutes(30);
            session.Tick();
            if (!input.IsEnabled) throw new Exception("open exit dialog must unlock on break");
        }
        finally { dialog.Close(); }
    }

    private static void CheckSession()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        var clock = new TestClock { Elapsed = TimeSpan.FromDays(5) };
        var session = new FocusSession(clock);
        var service = session.Pomodoro;
        var count = 0;
        service.WorkCompleted += () => count++;
        service.LoadConfig(new AppSettings { PomodoroWorkMinutes = 1, PomodoroShortBreakMinutes = 2 });
        session.ToggleFree();
        service.Start();
        clock.Elapsed += TimeSpan.FromSeconds(20);
        var before = session.Snapshot();
        foreach (var hours in new[] { 24, -48 })
        {
            clock.WallOffset = TimeSpan.FromHours(hours);
            session.Tick();
            Check(session.Snapshot() == before, "manual wall clock adjustment must not affect either timer");
        }
        session.ToggleFree();
        service.Pause();
        clock.Elapsed += TimeSpan.FromHours(2);
        session.Tick();
        Check(session.FreeElapsed.TotalSeconds == 20 && service.Remaining().TotalSeconds == 40, "paused clocks must stay frozen");
        session.ToggleFree();
        service.Resume();
        clock.Elapsed += TimeSpan.FromHours(8);
        session.Tick();
        session.Tick();
        var state = session.Snapshot();
        Check(state.FreeElapsed == TimeSpan.FromHours(8) + TimeSpan.FromSeconds(20) && state.FreeRunning, "free timer includes sleep");
        Check(state.Phase == PomodoroService.Phase.ShortBreak && state.Remaining.TotalMinutes == 2 &&
              state.CompletedCycles == 1 && count == 1, "wake must advance once to a full break without a view");
        session.ResetFree();
        Check(!session.FreeStarted && !session.FreeRunning && session.FreeElapsed == TimeSpan.Zero && service.IsRunning, "independent free reset");
        clock.Elapsed += TimeSpan.FromMinutes(2);
        session.Tick();
        Check(service.CurrentPhase == PomodoroService.Phase.Work && count == 1, "break completion must not repeat work reminder");
        service.SetPreviewMode(true);
        service.ToggleForcedFocus();
        service.Start();
        service.SetPreviewMode(false);
        Check(!ForcedFocus.Active && !service.ForcedWanted && !service.IsRunning, "preview selection must not become a real lock");
        var production = new FocusSession();
        production.ToggleFree();
        Check(production.FreeElapsed >= TimeSpan.Zero, "Windows interrupt time is available");
    }
}
