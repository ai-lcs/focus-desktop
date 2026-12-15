#if INTEGRATION
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using focus_desktop.Services;
using WebView = Microsoft.Web.WebView2.WinForms.WebView2;

namespace focus_desktop;

// Only the isolated measurement build synthesizes input. Times share Windows' performance counter.
internal static class StartupProbe
{
#if STARTUP_PROBE
    private static readonly Dictionary<string, long> Samples = new();

    [Conditional("STARTUP_PROBE")]
    internal static void Mark(string stage) => Samples[stage] = Stopwatch.GetTimestamp();

    [Conditional("STARTUP_PROBE")]
    internal static void Prepare(MainWindow window)
    {
        window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        window.Left = window.Top = -15000;
        window.ShowActivated = window.ShowInTaskbar = false;
    }

    [Conditional("STARTUP_PROBE")]
    internal static async void Click(WebView view, FocusSession session, MainWindow window)
    {
        try
        {
            await Task.Yield();
            var core = view.CoreWebView2;
            var position = await core.ExecuteScriptAsync("""
                (()=>{const r=document.querySelector('#playFree').getBoundingClientRect();
                return [r.x+r.width/2, r.y+r.height/2];})()
                """);
            var point = JsonSerializer.Deserialize<double[]>(position)!;
            foreach (string type in new[] { "mousePressed", "mouseReleased" })
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    JsonSerializer.Serialize(new { type, x = point[0], y = point[1], button = "left", clickCount = 1 }));
            for (int i = 0; i < 200; i++)
            {
                if (session.FreeRunning &&
                    await core.ExecuteScriptAsync("document.getElementById('playFree').dataset.state==='pause'") == "true")
                {
                    Mark("confirmed");
                    File.WriteAllText(Path.Combine(Paths.DataDir, "probe.json"), JsonSerializer.Serialize(Samples));
                    return;
                }
                await Task.Delay(10);
            }
            throw new TimeoutException("Free timer did not respond");
        }
        catch (Exception ex) { CrashReporter.Write(ex, "startup-probe"); }
        finally { window.Close(); }
    }
#else
    [Conditional("STARTUP_PROBE")]
    internal static void Mark(string stage) { }
    [Conditional("STARTUP_PROBE")]
    internal static void Prepare(MainWindow window) { }
    [Conditional("STARTUP_PROBE")]
    internal static void Click(WebView view, FocusSession session, MainWindow window) { }
#endif
}
#endif
