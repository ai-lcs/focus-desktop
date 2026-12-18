using System.Diagnostics;
using System.IO;
using System.Text.Json;
using focus_desktop.Services;

internal static class RecoveryChecks
{
    // No desktop ownership, taskbar or keyboard operations. Only a disposable profile.
    public static int Run()
    {
        Paths.EnsureDirectories();
        int failures = 0;
        void Check(bool ok, string name)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
            if (!ok) failures++;
        }

        var marker = Paths.SessionStateFile;
        Check(WatchdogService.CountMissedPulses(14, false, 2000) == 15
            && WatchdogService.CountMissedPulses(14, true, 2000) == 0
            && WatchdogService.CountMissedPulses(14, false, 60000) == 0,
            "UI stall counter resets on heartbeat or long sleep");
        foreach (var invalid in new[] { "{}", "null", """{"focus_mode_active":"false"}""", "{" })
        {
            File.WriteAllText(marker, invalid);
            Check(RecoveryService.WasActiveLastTime()
                && !RecoveryService.TryGetRecoverableSession(out _, out _)
                && File.ReadAllText(marker) == invalid, "unknown state cannot be overwritten: " + invalid);
        }

        using var parent = Process.GetCurrentProcess();
        var ticks = parent.StartTime.ToUniversalTime().Ticks;
        var generation = Guid.NewGuid().ToString("N");
        string State(bool? started) => JsonSerializer.Serialize(new
        {
            focus_mode_active = true, appbar_expected = false, parent_pid = parent.Id,
            parent_start_ticks = ticks, session_generation = generation, desktop_change_started = started
        });
        File.WriteAllText(marker, State(false));
        if (!DesktopSessionCoordinator.TryAcquireNamed("focus-test-" + generation, out var lease, out _)) return 2;
        using (lease)
        {
            Check(RecoveryService.TryGetRecoverableSession(out var session, out _) && session != null,
                "prepared session has a verified owner");
            Check(RecoveryService.TryReadOriginalTaskbarState(out _, out var restore) && !restore,
                "a crash during preparation requires no shell call");
            Check(!RecoveryService.TryBeginDesktopChange("stale") && File.ReadAllText(marker) == State(false),
                "a stale generation cannot arm takeover");
            Check(RecoveryService.TryBeginDesktopChange(generation)
                && RecoveryService.TryReadOriginalTaskbarState(out _, out restore) && restore,
                "persist desktop change before calling Explorer");
            File.WriteAllText(marker, State(null));
            Check(RecoveryService.TryReadOriginalTaskbarState(out _, out restore) && restore,
                "older active records still require restoration");
            using var reader = File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var release = Task.Run(() => { Thread.Sleep(80); reader.Dispose(); });
            try
            {
                Check(RecoveryService.TryMarkCleanIfCurrent(session) && !RecoveryService.WasActiveLastTime(),
                    "clean marker survives a transient file sharing conflict");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Check(false, "clean marker write threw on a transient sharing conflict"); }
            release.Wait();
            Check(RecoveryService.RequiresEntryConfirmation, "repaired session waits for explicit entry");
            File.WriteAllText(marker, State(true));
            Check(RecoveryService.TryMarkCleanIfCurrent(session, confirmNextEntry: false)
                && !RecoveryService.RequiresEntryConfirmation, "normal exit permits configured auto-entry");
        }
        if (failures != 0) return 1;

        // Exercise the actual product watchdog against a short-lived owner. No shell
        // state changed: the only record supplied is explicitly pre-takeover.
        foreach (var replaceOwner in new[] { false, true })
        {
            var id = Guid.NewGuid().ToString("N");
            using var ownerReady = new EventWaitHandle(false, EventResetMode.ManualReset, "FocusDesk.Ready.test-" + id);
            using var finish = new EventWaitHandle(false, EventResetMode.ManualReset, "FocusDesk.TestFinish.test-" + id);
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, "FocusDesk.Ready." + id);
            using var pulse = new EventWaitHandle(false, EventResetMode.AutoReset, "FocusDesk.Pulse." + id);
            using var owner = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--watchdog 0 0 test-{id}")
                { UseShellExecute = false, CreateNoWindow = true })!;
            if (!ownerReady.WaitOne(5000)) return 2;
            var started = owner.StartTime.ToUniversalTime().Ticks;
            File.WriteAllText(marker, JsonSerializer.Serialize(new
            {
                focus_mode_active = true, appbar_expected = false, parent_pid = owner.Id,
                parent_start_ticks = started, session_generation = id, desktop_change_started = false
            }));
            if (!ProfileUsageLease.TryAcquire(Paths.DataDir, out var profile, out _)) return 2;
            using var watchdog = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "focus-desktop.exe"),
                $"--watchdog {owner.Id} {started} {id}") { UseShellExecute = false, CreateNoWindow = true })!;
            using (profile)
            {
                if (!ready.WaitOne(8000)) return 2;
                finish.Set();
                if (!owner.WaitForExit(3000)) return 2;
                Thread.Sleep(450);
                Check(!watchdog.HasExited && RecoveryService.WasActiveLastTime(), "watchdog waits while profile busy");
                if (replaceOwner) File.WriteAllText(marker, State(false));
            }
            if (!watchdog.WaitForExit(16000)) return 2;
            Check(watchdog.ExitCode == 0 && (replaceOwner
                ? File.ReadAllText(marker) == State(false)
                : !RecoveryService.WasActiveLastTime() && RecoveryService.RequiresEntryConfirmation), replaceOwner
                ? "stale watchdog leaves replacement session intact"
                : "watchdog automatically finishes after profile unlock");
        }
        return failures == 0 ? 0 : 1;
    }
}
