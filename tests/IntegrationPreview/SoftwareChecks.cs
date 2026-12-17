using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using focus_desktop;
using focus_desktop.Services;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using WebView = Microsoft.Web.WebView2.WinForms.WebView2;

static class SoftwareChecks
{
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint processId);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool PostMessage(nint hwnd, int msg, nint wParam, nint lParam);
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // Two renamed copies of the integration apphost share DLLs, but have distinct Win32 identities.
    public static bool TryRunFixture()
    {
        var path = Environment.ProcessPath!;
        if (Path.GetFileName(path) is not ("DockSampleA.exe" or "DockSampleB.exe")) return false;
        File.WriteAllText($"{path}.{Environment.ProcessId}.started", "");
        Thread.Sleep(350);
        var app = new Application();
        var window = new Window
        {
            Title = Path.GetFileName(path), Width = 220, Height = 120, Left = -14000, Top = -14000,
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual
        };
        // Like the RuntimeFlow fixture, allow a return to our parent after this window is activated.
        if (uint.TryParse(Environment.GetEnvironmentVariable("FOCUS_TEST_RETURN_PID"), out var parent))
            window.Activated += (_, _) => AllowSetForegroundWindow(parent);
        window.Loaded += async (_, _) =>
        {
            File.WriteAllText($"{path}.{Environment.ProcessId}.hwnd", new System.Windows.Interop.WindowInteropHelper(window).Handle.ToString());
            await Task.Delay(TimeSpan.FromMinutes(4));
            window.Close();
        };
        app.Run(window);
        return true;
    }

    static IEnumerable<T> Controls<T>(DependencyObject node) where T : FrameworkElement
    {
        if (node is T control) yield return control;
        else for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Controls<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    static T? Find<T>(Window owner, string id) where T : FrameworkElement =>
        Controls<T>(owner).FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == id);

    static void Click(Window owner, string id)
    {
        if (Find<Button>(owner, id) is not { IsVisible: true, IsEnabled: true } button)
            throw new Exception("Unavailable button " + id);
        typeof(Button).GetMethod("OnClick", Flags)!.Invoke(button, null);
    }

    static async Task Wait(string label, Func<bool> ready)
    {
        var watch = Stopwatch.StartNew();
        while (!ready())
        {
            if (watch.Elapsed.TotalSeconds > 20) throw new TimeoutException(label);
            await Task.Delay(40);
        }
    }

    static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        Console.WriteLine("PASS software " + label);
    }

    public static async Task RunAsync(MainWindow w, Func<Window, Task> capture, bool quick)
    {
        var folder = AppContext.BaseDirectory;
        if (Paths.DataDir != Path.Combine(folder, "preview-data")) throw new Exception("data guard");
        var config = File.ReadAllBytes(Paths.ConfigFile);
        object? Read(string key) => typeof(MainWindow).GetField(key, Flags)!.GetValue(w);
        object? Call(string key, params object[] args) => typeof(MainWindow).GetMethod(key, Flags)!.Invoke(w, args);
        var focus = (FocusModeService)Read("_focus")!;
        var session = (FocusSession)typeof(MainWindow).GetProperty("Session", Flags)!.GetValue(w)!;
        var web = (WebTabService)Read("_web")!;
        var tabs = web.Tabs.Select(t => t.View).ToArray();
        var page = web.Tabs.Single(t => t.Id == "qa1").View!;
        var home = (WebView)Read("_homeView")!;
        Task<string> Js(string script) => home.CoreWebView2.ExecuteScriptAsync(script);
        string Active() => (string)Read("_activeSoftware")!;
        string Notice() => ((TextBlock)Read("_softwareNotice")!).Text;
        string[] Rail() => Controls<Button>(w).Select(AutomationProperties.GetAutomationId)
            .Where(id => id.StartsWith("app_")).Select(id => id[4..]).ToArray();
        ExternalAppEntry Create(string name)
        {
            var path = Path.Combine(folder, name + ".exe");
            File.Copy(Path.Combine(folder, "IntegrationPreview.exe"), path);
            return ExternalAppCatalog.Resolve(path);
        }
        var a = Create("DockSampleA");
        var b = Create("DockSampleB");
        var samples = new[] { a, b };
        var parentWindow = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        string[] Starts(ExternalAppEntry entry) => Directory.GetFiles(folder, entry.DisplayName + ".exe.*.started");
        Process Fixture(string marker)
        {
            var pid = int.Parse(Path.GetFileNameWithoutExtension(marker).Split('.')[^1]);
            var process = Process.GetProcessById(pid);
            if (!string.Equals(process.MainModule!.FileName, marker[..^($".{pid}.started".Length)], StringComparison.OrdinalIgnoreCase))
                throw new Exception("Fixture identity mismatch");
            return process;
        }

        nint Handle(Process child)
        {
            var file = $"{child.MainModule!.FileName}.{child.Id}.hwnd";
            if (!File.Exists(file) || !nint.TryParse(File.ReadAllText(file), out var hwnd)) return 0;
            GetWindowThreadProcessId(hwnd, out var owner);
            return owner == child.Id ? hwnd : 0;
        }

        async Task Manage(Func<Window, Task> edit)
        {
            Call("OpenHomeSettings");
            var launch = Js("document.getElementById('softwareManager').click()");
            Window? dialog = null;
            try
            {
                await Wait("open software manager", () =>
                    (dialog = w.OwnedWindows.Cast<Window>().FirstOrDefault(d => d.Title == "软件管理")) != null);
                await Wait("scan", () => Find<Button>(dialog!, "SoftwareManagerSave")?.IsEnabled == true);
                await edit(dialog!);
                await Wait("close software manager", () => !dialog!.IsVisible);
            }
            finally { if (dialog?.IsVisible == true) dialog.Close(); }
            await launch;
            await Js("if(document.getElementById('prefs').open) document.getElementById('closePrefs').click()");
        }

        void Saved(params ExternalAppEntry[] expected)
        {
            var cfg = AppSettings.LoadOrDefault(out var status);
            var ids = expected.Select(e => e.Id);
            Check(status == AppSettings.ConfigLoadStatus.Valid && cfg.ExternalAppsConfirmed == true &&
                cfg.ExternalApps!.Select(e => e.Id).SequenceEqual(ids) &&
                cfg.ExternalApps!.Select(e => e.Order).SequenceEqual(Enumerable.Range(0, expected.Length)) &&
                Rail().SequenceEqual(ids), $"saved order and rail ({expected.Length})");
            JsonObject Other(byte[] bytes)
            {
                var obj = JsonNode.Parse(bytes)!.AsObject();
                obj.Remove("externalApps");
                obj.Remove("externalAppsConfirmed");
                return obj;
            }
            Check(JsonNode.DeepEquals(Other(config), Other(File.ReadAllBytes(Paths.ConfigFile))), "non-software settings retained");
        }

        try
        {
            Check(!focus.IsActive && Rail().Length == 0, "isolated empty rail");
            await Manage(async dialog =>
            {
                var picker = Controls<ExternalAppSelectionControl>(dialog).Single();
                var search = Find<TextBox>(dialog, "ExternalAppsSearch")!;
                search.Text = "DockSample";
                foreach (var entry in samples)
                {
                    var candidate = ExternalAppCatalog.Resolve(entry.ExecutablePath!);
                    candidate.Kind = ExternalAppEntry.ShellLinkKind;
                    candidate.ShortcutPath = Path.Combine(folder, "missing.lnk");
                    picker.GetType().GetMethod("AddEntry", Flags)!.Invoke(picker, [candidate, null]);
                    var check = Find<CheckBox>(dialog, "ExternalApp_" + entry.Id)!;
                    check.IsChecked = true;
                }
                await Task.Delay(250);
                Click(dialog, "ExternalAppUp_" + b.Id);
                foreach (var entry in samples)
                    picker.GetType().GetMethod("UseBrowsedEntry", Flags)!.Invoke(picker, [entry]);
                Check(picker.GetSelectedEntries().All(e => e.ShortcutPath == null), "reselected executables replaced missing shortcuts");
                await capture(dialog);
                Click(dialog, "SoftwareManagerSave");
            });
            Saved(b, a);
            await Wait("software icons", () => samples.All(e =>
                AutomationProperties.GetItemStatus(Find<Button>(w, "app_" + e.Id)!) == "icon"));
            await capture(w);
            var bars = Read("_bars")!;
            var header = (FrameworkElement)bars.GetType().GetProperty("Header")!.GetValue(bars)!;
            var sidebar = (FrameworkElement)bars.GetType().GetProperty("Sidebar")!.GetValue(bars)!;
            var originalWidth = w.Width;
            foreach (var scale in new[] { 100, 125, 150, 200 })
            {
                w.Width = 1920d * 100 / scale - 80;
                w.UpdateLayout();
                foreach (var bar in new[] { header, sidebar })
                {
                    var dpi = 96d * scale / 100;
                    var image = new RenderTargetBitmap((int)Math.Ceiling(bar.ActualWidth * scale / 100),
                        (int)Math.Ceiling(bar.ActualHeight * scale / 100), dpi, dpi, PixelFormats.Pbgra32);
                    image.Render(bar);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(image));
                    using var output = File.Create(Path.Combine(folder, (bar == header ? "header" : "rail") + scale + ".png"));
                    encoder.Save(output);
                }
                var sites = Controls<Button>(header).Where(button => AutomationProperties.GetAutomationId(button).StartsWith("tab_qa")).ToList();
                var exit = Controls<Button>(header).Single(button => AutomationProperties.GetName(button) == "退出");
                Check(sites.Count == 5 && sites.All(button => button.ActualWidth > 0 && button.IsVisible)
                    && exit.TranslatePoint(new System.Windows.Point(exit.ActualWidth, 0), header).X <= header.ActualWidth + 1,
                    $"five sites and exit within simulated {scale}% layout");
            }
            w.Width = originalWidth;
            w.UpdateLayout();
            var saved = File.ReadAllBytes(Paths.ConfigFile);
            await Manage(async dialog =>
            {
                Click(dialog, "ExternalAppRemove_" + a.Id);
                using (File.Open(Paths.ConfigFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Click(dialog, "SoftwareManagerSave");
                    await Wait("failed save message", () =>
                        Find<TextBlock>(dialog, "SoftwareManagerError") is { IsVisible: true, Text.Length: > 0 });
                }
                Click(dialog, "SoftwareManagerCancel");
            });
            Check(saved.SequenceEqual(File.ReadAllBytes(Paths.ConfigFile)), "failed save and cancel retained exact bytes");
            Saved(b, a);

            await Js("document.getElementById('playFree').click()");
            await Wait("timer running", () => session.FreeRunning);
            Click(w, "tab_qa1");
            Environment.SetEnvironmentVariable("FOCUS_TEST_RETURN_PID", Environment.ProcessId.ToString());
            int clicks = quick ? 3 : 50;
            for (int i = 0; i < clicks; i++) Click(w, "app_" + a.Id);
            await Wait("first launch", () => Starts(a).Length > 0);
            var service = Read("_softwareWindows");
            Call("UpdateSoftware", (object)new[] { a, b });
            Click(w, "app_" + a.Id);
            Check(service == Read("_softwareWindows"), "reorder kept pending launch service");
            using var first = Fixture(Starts(a).Single());
            await Wait("first window", () => Handle(first) != 0);
            await Task.Delay(500);
            Check(Starts(a).Length == 1, $"{clicks} rapid rail clicks and reorder created one process");
            var hwnd = Handle(first);
            ShowWindowAsync(hwnd, 6);
            await Wait("minimized and cleared", () => IsIconic(hwnd) && Active() == "");
            Click(w, "app_" + a.Id);
            await Wait("restored window", () => !IsIconic(hwnd));
            Click(w, "app_" + b.Id);
            await Wait("second launch", () => Starts(b).Length > 0);
            using var second = Fixture(Starts(b).Single());
            await Wait("second window", () => Handle(second) != 0);
            var hwndB = Handle(second);
            await Task.Delay(400);

            Task<bool> ActivatePreview() => (Task<bool>)Call("ActivateWorkspaceAsync")!;

            // A simulated WPF click alone does not grant the test host Windows foreground rights.
            if (GetForegroundWindow() != parentWindow)
            {
                Console.WriteLine("Focusing the test window once before the measured round trips.");
                System.Windows.Automation.AutomationElement.FromHandle(parentWindow).SetFocus();
                await Task.Delay(180);
            }
            int foreground = 0, returns = 0, complete = 0;
            Console.WriteLine("Preview fixture: production workspace activation with cooperative return permission, simulated button clicks.");
            string[] destinations = ["qa1", "home", "files", "qa2", "files", "home", "qa1", "qa2"];
            var reading = web.Tabs.Single(t => t.Id.StartsWith("pdf-"));
            var strip = (ScrollViewer)Read("_fileStrip")!;
            int rebuilds = 0, backgroundResizes = 0, homeResizes = 0, readerResizes = 0;
            reading.View!.SizeChanged += (_, _) => readerResizes++;
            home.SizeChanged += (_, _) => homeResizes++;
            var background = web.Tabs.Single(t => t.Id == "qa3").View!;
            background.SizeChanged += (_, _) => backgroundResizes++;
            var watch = Stopwatch.StartNew();
            int attempts = quick ? destinations.Length : 100;
            for (int i = 0; i < attempts; i++)
            {
                var entry = samples[i % 2];
                var startedHere = await ActivatePreview() && GetForegroundWindow() == parentWindow && Active() == "";
                var previousStrip = strip.Content;
                var timing = Stopwatch.StartNew();
                await (Task)Call("ActivateSoftwareAsync", entry.Id)!;
                var expected = i % 2 == 0 ? hwnd : hwndB;
                var outbound = timing.ElapsedMilliseconds;
                var actual = GetForegroundWindow();
                var selected = Active() == entry.Id;
                var notice = Notice();
                var reached = actual == expected && !IsIconic(expected) && selected && notice == "";
                if (reached) foreground++;
                else if (notice != "" && !notice.Contains("Windows")) throw new Exception("Switch failed " + notice);
                if (previousStrip != strip.Content) rebuilds++;
                var id = destinations[i % destinations.Length];
                timing.Restart();
                var returning = ActivatePreview();
                var activationMs = timing.ElapsedMilliseconds;
                Click(w, "tab_" + id);
                var selectedMs = timing.ElapsedMilliseconds;
                var returned = await returning;
                var focusedMs = timing.ElapsedMilliseconds;
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                returned &= GetForegroundWindow() == parentWindow && Active() == "";
                if (returned) returns++;
                if (startedHere && reached && returned) complete++;
                var dispatchMs = timing.ElapsedMilliseconds;
                var destination = id == "files" ? reading.Id : id;
                var view = id == "home" ? home : web.Tabs.Single(t => t.Id == destination).View!;
                var script = id switch
                {
                    "home" => "(()=>{const b=document.getElementById('playFree');b.focus();return document.activeElement===b})()",
                    "files" => "(()=>{const y=scrollY;scrollBy(0,-8);const ok=scrollY<y;scrollTo(0,y);return ok})()",
                    _ => "(()=>{const t=document.getElementById('draft'),v=t.value;t.focus();t.value+='测';const ok=t.value===v+'测';t.value=v;return ok})()"
                };
                if (id != "home" && view.Size != view.Parent!.ClientSize)
                    throw new Exception("Active view did not fit " + id);
                if (!view.Visible || await view.CoreWebView2.ExecuteScriptAsync(script) != "true")
                    throw new Exception("No DOM response on " + id);
                Console.WriteLine($"Round {i + 1}: start={startedHere}, selected={selected}, app={reached}, back={returned}, outMs={outbound}, activateMs={activationMs}, selectedMs={selectedMs}, focusedMs={focusedMs}, dispatchMs={dispatchMs}, domMs={timing.ElapsedMilliseconds}, tab={id}, notice={notice}");
                if (id == "files")
                    Check(await reading.View!.CoreWebView2.ExecuteScriptAsync("window.scrollY>400") == "true",
                        "return to current reading tab kept scroll position");
                if ((string)Read("_activeTab")! != destination || focus.IsActive || !session.FreeRunning ||
                    !tabs.SequenceEqual(web.Tabs.Select(t => t.View)) || File.Exists(Paths.SessionStateFile))
                    throw new Exception("State changed on round trip " + i);
            }
            Console.WriteLine($"{attempts} attempts in {watch.ElapsedMilliseconds}ms, measured foreground app={foreground}, preview={returns}");
            Console.WriteLine($"Confirmed round trips {complete}/{attempts}");
            Console.WriteLine($"File strip rebuilds on switch out: {rebuilds}, background resizes: {backgroundResizes}, home resizes: {homeResizes}, reader resizes: {readerResizes}");
            Check(rebuilds == 0 && backgroundResizes == 0 && homeResizes == 0, "inactive file strip and background pages kept layout");
            if (complete != attempts)
            {
                Console.WriteLine("INCOMPLETE Not all foreground transitions and selections were confirmed.");
                ForegroundIncomplete = true;
            }
            Check(samples.All(e => Starts(e).Length == 1), $"no duplicate launches during {attempts} switches");
            Check(session.FreeElapsed.TotalSeconds > 1 && await page.CoreWebView2.ExecuteScriptAsync(
                "document.getElementById('draft').value==='saved'") == "true", "timer advanced and browser draft survived");

            await (Task)Call("ActivateSoftwareAsync", b.Id)!;
            if (!PostMessage(Handle(second), 16, 0, 0)) throw new Exception("Fixture close rejected");
            await second.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Wait("closed software cleared", () => Active() == "");
            Check((string)Read("_activeTab")! == "qa2" && !first.HasExited, "close preserved tab and other process");
            File.Delete(b.ExecutablePath!);
            Click(w, "app_" + b.Id);
            await Wait("missing executable feedback", () => Notice().Contains("不存在"));
            Check(saved.SequenceEqual(File.ReadAllBytes(Paths.ConfigFile)), "missing target retained saved list");
            Click(w, "tab_home");
            await Js("document.getElementById('clearFree').click()");
            await Wait("timer cleared", () => !session.FreeStarted);
            Check(await Js("document.getElementById('task').value==='目标 A' && document.getElementById('done').getAttribute('aria-pressed')==='true'") == "true",
                "goal and completion preserved");
            await Manage(dialog =>
            {
                Click(dialog, "ExternalAppRemove_" + b.Id);
                Click(dialog, "SoftwareManagerSave");
                return Task.CompletedTask;
            });
            Saved(a);
            await Manage(dialog =>
            {
                Click(dialog, "ExternalAppRemove_" + a.Id);
                Click(dialog, "SoftwareManagerSave");
                return Task.CompletedTask;
            });
            Saved();
            Check(!first.HasExited && !focus.IsActive, "removal leaves fixture open without desktop takeover");
        }
        finally
        {
            Environment.SetEnvironmentVariable("FOCUS_TEST_RETURN_PID", null);
            foreach (var marker in samples.SelectMany(Starts))
            {
                try
                {
                    using var child = Fixture(marker);
                    var handle = Handle(child);
                    if (handle != 0) PostMessage(handle, 16, 0, 0);
                    if (!child.WaitForExit(4000)) child.Kill();
                }
                catch (ArgumentException) { } // Already exited.
            }
            File.WriteAllBytes(Paths.ConfigFile, config);
        }
    }

    public static bool ForegroundIncomplete { get; private set; }
}
