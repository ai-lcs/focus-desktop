using System.Net;
using System.Net.Sockets;
using System.Text;
using focus_desktop;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using focus_desktop.Services;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using WebView = Microsoft.Web.WebView2.WinForms.WebView2;

class Probe
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0 && SoftwareChecks.TryRunFixture()) return 0;
        if (Paths.DataDir != Path.Combine(AppContext.BaseDirectory, "preview-data")) throw new Exception("data guard");
        Paths.EnsureDirectories();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var product = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ProductApp.xaml"));
        XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var resources = new XElement(p + "ResourceDictionary", new XAttribute(XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2006/xaml"), product.Root!.Element(p + "Application.Resources")!.Elements());
        app.Resources = (ResourceDictionary)XamlReader.Parse(resources.ToString());
        app.Startup += async (_, _) =>
        {
            try
            {
                var software = args.Contains("--software");
                await Verify(args[0], args.Contains("--browser-exit"), software, args.Contains("--quick"))
                    .WaitAsync(TimeSpan.FromSeconds(software ? 600 : 120));
                app.Shutdown(SoftwareChecks.ForegroundIncomplete ? 2 : 0);
            }
            catch (Exception e) { Console.WriteLine(e); app.Shutdown(1); }
        };
        return app.Run();
    }
    static IEnumerable<Button> Buttons(DependencyObject node)
    {
        if (node is Button b) yield return b;
        else for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var item in Buttons(VisualTreeHelper.GetChild(node, i))) yield return item;
    }
    static async Task Verify(string root, bool testBrowserExit, bool testSoftware, bool quick)
    {

        if (File.Exists(Paths.ConfigFile)) throw new Exception("Use a fresh run folder.");
        Directory.CreateDirectory(root);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var slowStarted = new TaskCompletionSource();
        var allowResponse = new TaskCompletionSource();
        using var icon = new MemoryStream();
        using (var bitmap = new System.Drawing.Bitmap(16, 16))
        {
            using var graphic = System.Drawing.Graphics.FromImage(bitmap);
            graphic.Clear(System.Drawing.Color.Teal);
            bitmap.Save(icon, System.Drawing.Imaging.ImageFormat.Png);
        }
        var iconBytes = icon.ToArray();
        int requests = 0;
        async Task Serve(TcpClient client)
        {
            using (client)
                try
                {
                    var stream = client.GetStream();
                    using var reader = new StreamReader(stream);
                    string? line = await reader.ReadLineAsync();
                    if (line == null) return;
                    Interlocked.Increment(ref requests);
                    while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                    if (line.StartsWith("GET /2 ")) { slowStarted.TrySetResult(); await allowResponse.Task; }
                    if (line.StartsWith("GET /icon.png "))
                    {
                        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nConnection: close\r\n\r\n"u8.ToArray());
                        await stream.WriteAsync(iconBytes);
                        return;
                    }
                    var response = "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n<title>QA</title><link rel='icon' href='/icon.png'><textarea id='draft'></textarea>";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
                }
                catch (IOException) { }
        }
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try { _ = Serve(await listener.AcceptTcpClientAsync()); }
                catch (SocketException) { break; }
                catch (ObjectDisposedException) { break; }
            }
        });
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var folder = Directory.CreateDirectory(Path.Combine(Paths.DataDir, "study")).FullName;
        var file = Path.Combine(folder, "学习记录.txt");
        File.WriteAllText(file, "focus-file-check\n" + string.Join('\n', Enumerable.Range(1, 80).Select(i => $"第 {i} 条学习记录")));
        var cfg = new AppSettings
        {
            SchemaVersion = 1,
            Configured = true,
            StudyFolder = folder,
            FocusQuote = "QA-quote",
            Whitelist = ["localhost"],
            LoginDomains = [],
            Sites = Enumerable.Range(1, 5).Select(i => new SiteCatalog.SiteEntry
            {
                Id = "qa" + i,
                Title = "站点 " + i,
                Url = $"http://localhost:{port}/{i}",
                Domains = ["localhost"]
            }).ToList()
        };
        cfg.Save();
        var config = File.ReadAllBytes(Paths.ConfigFile);
        var focus = new FocusModeService();
        var options = new AppOptions(false, false, false, true);
        var service = new WebTabService();
        await service.EnsureEnvironmentAsync();
        var w = new MainWindow(options, focus, service);
        var type = w.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object? Read(string key) => type.GetField(key, flags)!.GetValue(w);
        object? Call(string key, params object[] args) => type.GetMethod(key, flags)!.Invoke(w, args);
        WebView? Home() => Read("_homeView") as WebView;
        string Active() => (string)Read("_activeTab")!;
        void Tab(string id) => Call("ActivateTab", id);
        Button? Find(string title) => Buttons(w).LastOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == title);
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = w.Top = -15000; w.ShowActivated = false; w.ShowInTaskbar = false;
        int calls = 0;
        Task Gate() => (Task)Call("EnterWhenReadyAsync", (Func<Task>)(() => { calls++; return Task.CompletedTask; }))!;
        var pending = Gate();
        if (calls != 0 || pending.IsCompleted) throw new Exception("Early desktop entry");
        w.Show();
        Task<string> Js(string js) => Home()!.CoreWebView2.ExecuteScriptAsync("(()=>{const $=id=>document.getElementById(id);return (" + js + ")})()");
        void Assert(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }
        async Task Wait(string label, Func<Task<bool>> test)
        {
            var t = Stopwatch.StartNew();
            while (!await test())
            {
                if (t.Elapsed.TotalSeconds > 12) throw new Exception("Timeout " + label + " active=" + Active() + " ready=" + Read("_homeReady"));
                await Task.Delay(50);
            }
            Console.WriteLine("PASS " + label);
        }
        Task Check(string label, string js = "true", Func<bool>? native = null) => Wait(label, async () =>
            (bool)Read("_homeReady")! && Home()?.CoreWebView2 != null && (native?.Invoke() ?? true) && await Js(js) == "true");
        async Task Capture(string file, Window? target = null)
        {
            await Task.Delay(500);
            target ??= w;
            var dpi = VisualTreeHelper.GetDpi(target);
            using var image = new System.Drawing.Bitmap((int)Math.Round(target.ActualWidth * dpi.DpiScaleX), (int)Math.Round(target.ActualHeight * dpi.DpiScaleY), System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var graphics = System.Drawing.Graphics.FromImage(image))
            {
                var dc = graphics.GetHdc();
                try { if (!PrintWindow(new WindowInteropHelper(target).Handle, dc, 2)) throw new Exception("PrintWindow failed"); }
                finally { graphics.ReleaseHdc(dc); }
            }
            image.Save(Path.Combine(root, file + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine($"PrintWindow {file}: {image.Width}x{image.Height} {dpi.PixelsPerInchX} dpi");
        }

        await Check("home initialized", "$('quote').textContent==='QA-quote' && document.body.dataset.scene==='tide'");
        var web = (WebTabService)Read("_web")!;
        var session = (FocusSession)type.GetProperty("Session", flags)!.GetValue(w)!;
        var pomo = session.Pomodoro;
        Assert(!focus.IsActive && web.Tabs.Count == 5 && web.Tabs.All(t => new Uri(t.InitialUrl).IsLoopback), "preview only and five loopback sites");
        await pending;
        await Gate();
        await Gate();
        Assert(calls == 3 && !focus.IsActive, "shared readiness check with simulated entry and no desktop ownership");
        Assert(web.Tabs.All(t => t.View == null), "no hidden website creation");
        await Task.Delay(850);
        await Capture("home");
        await Js("chrome.webview.postMessage({token:'wrong',type:'free.start',id:99})");
        await Js("chrome.webview.postMessage({token:location.hash.slice(1),type:'pomo.mode',minutes:-999,id:-1})");
        await Js("chrome.webview.postMessage('garbage')");
        await Task.Delay(300);
        Assert(!session.FreeStarted && pomo.WorkMinutes == 25, "malformed messages ignored");
        await Js("""
            $('editTask').click(),
            $('task').dispatchEvent(new CompositionEvent('compositionstart')),
            $('task').value='mu', $('task').dispatchEvent(new Event('input')),
            $('task').dispatchEvent(new KeyboardEvent('keydown',{code:'Space',bubbles:true,isComposing:true})),
            $('task').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))
            """);
        await Task.Delay(150);
        Assert(!session.FreeStarted && (string)Read("_goal")! == "" && await Js("document.activeElement===$('task') && $('task').value==='mu'") == "true",
            "IME preedit kept focus without saving or toggling timer");
        await Js("""
            $('task').value='目标 A', $('task').dispatchEvent(new CompositionEvent('compositionend')),
            $('task').dispatchEvent(new KeyboardEvent('keydown',{code:'Space',bubbles:true})),
            $('task').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true})),
            $('done').click()
            """);
        await Check("Enter leaves committed goal and Space in input did not start timer",
            "document.activeElement!==$('task') && $('done').getAttribute('aria-pressed')==='true'",
            () => (bool)Read("_goalDone")! && !session.FreeStarted);
        await Js("$('task').dispatchEvent(new CompositionEvent('compositionstart')), $('task').dispatchEvent(new CompositionEvent('compositionend'))");
        await Check("cancelled composition kept completed goal", "$('done').getAttribute('aria-pressed')==='true'", () => (bool)Read("_goalDone")!);
        Call("OpenHomeSettings");
        await Check("settings", "$('prefs').open");
        Assert(await Js("""['softwareManager','studyFolder'].every(id=>$(id).clientHeight>=40 && $(id).scrollWidth<=$(id).clientWidth) && $('closePrefs').querySelector('kbd').textContent==='Esc'""") == "true",
            "settings actions fit and Esc is grouped with close");
        await Js("($('stars').click(), $('frost').value='34', $('frost').dispatchEvent(new Event('input')), $('showQuote').click())");
        var path = Path.Combine(Paths.DataDir, "appearance.json");
        await Check("appearance changes", "$('quote').hidden && $('frost').value==='34' && document.body.dataset.scene==='stars'",
            () => File.Exists(path) && File.ReadAllText(path).Contains("34"));
        await Check("appearance save confirmed", "$('saveStatus').textContent.includes('已保存')");
        await Capture("settings");
        await Js("$('closePrefs').click()");
        await Js("($('playFree').click(),$('playFree').click())");
        await Check("free started", "$('elapsed').textContent!=='00:00:00'", () => session.FreeRunning);
        Tab("files");
        await Wait("mini on files", () => Task.FromResult(Active() == "files" && Find("返回计时器") != null));
        string MiniTime() => ((TextBlock)Find("返回计时器")!.Content).Text;
        var initialTime = MiniTime();
        await Capture("mini");
        await Wait("mini advances away from home", () => Task.FromResult(MiniTime() != initialTime));
        Find("返回计时器")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Check("mini returns home", "true", () => Active() == "home");
        await Js("$('playFree').click()");
        await Check("pause free", "true", () => !session.FreeRunning && session.FreeStarted);
        // Simulate a paused multi-day session in this window only.
        typeof(FocusSession).GetField("_accumulated", flags)!.SetValue(session, new TimeSpan(2, 3, 4, 5));
        Call("SyncHome");
        await Check("elapsed hours do not wrap at midnight", "$('elapsed').textContent==='51:04:05'");
        Tab("files");
        await Wait("mini matches multi-day session", () => Task.FromResult(Find("返回计时器") != null && MiniTime() == "51:04:05"));
        Tab("home");
        await Js("$('clearFree').click()");
        await Check("reset free", "$('elapsed').textContent==='00:00:00'", () => !session.FreeStarted);
        await Js("document.querySelector('[data-min=\"15\"]').click()");
        await Check("pomo 15", "$('remaining').textContent==='15:00'", () => pomo.WorkMinutes == 15);
        await Js("$('start').click()");
        await Check("pomo start", "$('phase').textContent==='专注中'", () => pomo.IsRunning);
        var freeRefresh = (System.Windows.Threading.DispatcherTimer)Read("_timer")!;
        await Js("$('playFree').click()");
        await Check("both clocks advance on one tick", "$('elapsed').textContent!=='00:00:00' && $('remaining').textContent!=='15:00'",
            () => session.FreeRunning && pomo.IsRunning && !freeRefresh.IsEnabled);
        await Js("$('start').click()");
        await Check("pomo pause", "$('phase').textContent==='已暂停'", () => !pomo.IsRunning);
        var elapsed = await Js("$('elapsed').textContent");
        await Check("free clock continues after pomo pause", $"$('elapsed').textContent!=={elapsed}",
            () => session.FreeRunning && freeRefresh.IsEnabled);
        await Js("$('clearFree').click()");
        await Check("free refresh stops on reset", "$('elapsed').textContent==='00:00:00'", () => !freeRefresh.IsEnabled);
        await Js("$('reset').click()");
        await Check("pomo reset", "$('phase').textContent==='准备专注'", () => pomo.CurrentPhase == PomodoroService.Phase.Idle);

        WebTabService.TabInfo Info(string id) => web.Tabs.Single(t => t.Id == id);
        Task Page(string id, string js) => Wait("page " + id, async () => Info(id).View?.CoreWebView2 is { } core && await core.ExecuteScriptAsync(js) == "true");
        bool Visible(string id) => Active() == id && ((FrameworkElement)w.FindName("HomeView")).IsVisible == (id == "home") &&
            ((FrameworkElement)w.FindName("WebHost")).IsVisible == (id != "home") &&
            (id == "home" ? !((FrameworkElement)w.FindName("WebHost")).IsVisible : Info(id).View is { Visible: true, Parent: { } parent } target && parent.Controls.GetChildIndex(target) == 0);
        var siteStart = Stopwatch.StartNew();
        Assert(requests == 0, "no site or icon requests before first selection");
        Tab("qa1");
        Console.WriteLine("First site selection (ms) " + siteStart.ElapsedMilliseconds);
        await Page("qa1", "!!document.getElementById('draft')");
        Console.WriteLine("First loopback site DOM (ms) " + siteStart.ElapsedMilliseconds);
        if (testSoftware)
            await Wait("site favicon displayed", () => Task.FromResult(Buttons(w).Any(b =>
                AutomationProperties.GetAutomationId(b) == "tab_qa1" && AutomationProperties.GetItemStatus(b) == "icon")));
        var browser = Info("qa1").View!;
        await browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('draft').value='saved';chrome.webview?.postMessage({type:'free.start',id:1})");
        Tab("qa2");
        await slowStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert(((TextBlock)Read("_opening")!).IsVisible && !((FrameworkElement)Read("WfHost")!).IsVisible,
            "slow first navigation shows native feedback");
        Tab("home");
        allowResponse.TrySetResult();
        await Page("qa2", "!!document.getElementById('draft')");
        Assert(Visible("home") && !session.FreeStarted, "slow response kept home and site message ignored");
        Tab("qa3");
        var old = Info("qa3");
        Call("CloseTabById", "qa3");
        Call("NavOrOpen", "qa3");
        await Page("qa3", "!!document.getElementById('draft')");
        Assert(Visible("qa3") && Info("qa3") != old && web.Tabs.Count == 5, "close and reopen during creation");
        for (var i = 1; i <= 56; i++) Directory.CreateDirectory(Path.Combine(folder, $"课件 {i:D2}"));
        Tab("files");
        var search = (System.Windows.Controls.TextBox)Read("SearchBox")!;
        var list = (System.Windows.Controls.ListBox)Read("FileList")!;
        var status = (TextBlock)Read("FilesStatus")!;
        search.Text = "不存在";
        search.Text = "课件";
        await Wait("latest search wins", () => Task.FromResult(list.Items.Count == 56));
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        var scroll = (ScrollViewer)list.Template.FindName("FilesScroll", list);
        scroll.ScrollToVerticalOffset(30);
        await Capture("scrolled");
        Console.WriteLine($"File list offset={scroll.VerticalOffset}, extent={scroll.ExtentHeight}, viewport={scroll.ViewportHeight}, realized={Buttons(list).Count()}");
        await Wait("virtualized file rows", () => Task.FromResult(scroll.VerticalOffset > 0 && Find("课件 33") != null
            && list.ItemContainerGenerator.ContainerFromIndex(0) == null));
        double offset = scroll.VerticalOffset;
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click(Find("课件 33")!);
        await Wait("empty child resets search", () => Task.FromResult(search.Text == "" && status.Text.Contains("为空")));
        Click((Button)Read("FilesBack")!);
        await Wait("parent search and scroll restored", () => Task.FromResult(search.Text == "课件" &&
            list.Items.Count == 56 && Math.Abs(scroll.VerticalOffset - offset) < 1));
        await Capture("directory");
        search.Text = "";
        var fileStart = Stopwatch.StartNew();
        Call("OpenFile", file);
        Console.WriteLine("First file selection (ms) " + fileStart.ElapsedMilliseconds);
        var fileId = web.Tabs.Single(t => new Uri(t.InitialUrl).IsFile).Id;
        await Page(fileId, "document.body.innerText.includes('focus-file-check')");
        Console.WriteLine("First file DOM (ms) " + fileStart.ElapsedMilliseconds);
        Assert(Visible(fileId) && web.Tabs.Count == 6, "local file outside five site slots");
        var readerView = Info(fileId).View!;
        await Page(fileId, "(window.scrollTo(0,560),window.scrollY>400)");
        Tab("qa1");
        Click(Find("学习文件")!);
        await Page(fileId, "window.scrollY>400");
        Assert(Visible(fileId) && readerView == Info(fileId).View, "header returns to the same reading surface");
        Click(Find("文件列表")!);
        Assert(Active() == "files", "file list is reachable separately");
        Call("OpenFile", file);
        Assert(Active() == fileId && readerView == Info(fileId).View, "reopening a file retains its tab");
        await Capture("file");
        var imagePath = Path.Combine(folder, "插图.png");
        Call("OpenFile", imagePath);
        var picture = Active();
        var retryPicture = (Button)Read("_retryTab")!;
        await Wait("missing image offers retry", () => Task.FromResult(retryPicture.IsVisible));
        File.WriteAllBytes(imagePath, iconBytes);
        Click(retryPicture);
        await Page(picture, "document.images[0]?.naturalWidth===16");
        Assert(((FrameworkElement)Read("WfHost")!).IsVisible, "image visible after retry");
        Call("CloseTabById", picture);
        Assert(Active() == fileId && readerView == Info(fileId).View, "close returns to adjacent loaded document");
        string[] ids = ["qa4", "qa5", "files", "qa1", fileId, "qa3", "qa2", "home"];
        int switches = quick ? 8 : 504;
        for (int i = 0; i < switches; i++)
        {
            Tab(ids[i % ids.Length]);
            if (i % 8 == 7) await Task.Delay(10);
        }
        await Page("qa4", "!!document.getElementById('draft')");
        await Page("qa5", "!!document.getElementById('draft')");
        Assert(Visible("home") && web.Tabs.Count == 6, $"{switches} rapid switches settle on home");
        var latencies = new List<double>();
        int loaded = quick ? 5 : 200;
        for (int i = 0; i < loaded; i++)
        {
            string id = $"qa{1 + i % 5}";
            var watch = Stopwatch.StartNew();
            Tab(id);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if (!Visible(id)) throw new Exception("Wrong foreground " + id);
            latencies.Add(watch.Elapsed.TotalMilliseconds);
        }
        latencies.Sort();
        Console.WriteLine($"PASS {loaded} loaded switches, dispatcher P95 {latencies[(int)Math.Ceiling(loaded * .95) - 1]:F2} ms");
        var count = web.Tabs.Count;
        var sixth = typeof(MainWindow).GetField("_sites", flags)!.GetValue(w) as List<SiteCatalog.SiteDef>;
        Call("OpenSite", sixth![0] with { AllowMulti = true }, true);
        Assert(web.Tabs.Count == count, "sixth site blocked with file open");
        Tab("qa1");
        await Page("qa1", "document.getElementById('draft').value==='saved'");
        Assert(Visible("qa1") && browser == Info("qa1").View, "draft and WebView retained");
        Tab("home");
        if (testSoftware)
        {
            await SoftwareChecks.RunAsync(w, dialog => Capture(dialog == w ? "software-rail" : "software-manager", dialog), quick);
            Assert(Find("切换软件栏") == null && Find("桌面") != null && Visible("home")
                && browser == Info("qa1").View, "fixed navigation and website retained");
            await Page("qa1", "document.getElementById('draft').value==='saved'");
        }
        async Task Rebuild()
        {
            var oldView = Home()!;
            Call("HomeFailed", "QA failure");
            try { await Gate(); throw new Exception("gate allowed failed home"); } catch (InvalidOperationException) { }
            Assert(calls == 3, "failed home cannot enter");
            await (Task)Call("LoadHomeAsync")!;
            await Check("rebuilt home", "$('task').value==='目标 A' && $('done').getAttribute('aria-pressed')==='true'", () => oldView.IsDisposed && Home() != oldView);
        }
        for (int i = 1; i <= 3; i++)
        {
            var oldToken = Read("_token");
            var beforeReload = Home()!;
            beforeReload.CoreWebView2.Reload();
            await Check($"reload {i} restored goal and released previous view",
                "$('task').value==='目标 A' && $('done').getAttribute('aria-pressed')==='true'",
                () => beforeReload.IsDisposed && Home() != beforeReload && !Equals(oldToken, Read("_token")));
            var sequence = (long)Read("_ack")!;
            await Js($"chrome.webview.postMessage({{token:'{oldToken}',type:'free.start',id:999}})");
            await Js($"chrome.webview.postMessage({{token:location.hash.slice(1),type:'free.start',id:{sequence}}})");
            // Use a subsequent acknowledged command as a barrier for both stale messages.
            await Js("($('done').click(), $('done').click())");
            await Check("stale token and duplicate sequence ignored before fresh commands", "true",
                () => (long)Read("_ack")! == sequence + 2 && (bool)Read("_goalDone")! && !session.FreeStarted);
        }
        await Js("document.body.dispatchEvent(new KeyboardEvent('keydown',{code:'Space',bubbles:true}))");
        await Check("Space starts timer after reload", "$('playFree').dataset.state==='pause'", () => session.FreeRunning);
        await Js("""
            document.body.dispatchEvent(new KeyboardEvent('keydown',{code:'Space',bubbles:true,repeat:true})),
            document.body.dispatchEvent(new KeyboardEvent('keydown',{code:'Space',bubbles:true,ctrlKey:true})),
            $('done').click()
            """);
        await Check("repeated and modified Space leave timer running", "true", () => !(bool)Read("_goalDone")! && session.FreeRunning);
        await Js("($('done').click(), $('clearFree').click())");
        await Check("goal restored and timer cleared", "true", () => (bool)Read("_goalDone")! && !session.FreeStarted);
        await Rebuild();
        await Check("appearance restored", "$('quote').hidden && $('frost').value==='34' && document.body.dataset.scene==='stars'");
        Assert(browser == Info("qa1").View && Visible("home"), "home retry kept website");
        var appearance = type.GetFields(flags).Single(f => f.FieldType.Name == "HomeAppearance").GetValue(w)!;
        var source = Path.Combine(folder, "wall.png");
        using (var bmp = new System.Drawing.Bitmap(160, 90)) bmp.Save(source, System.Drawing.Imaging.ImageFormat.Png);
        async Task Import()
        {
            await (Task)appearance.GetType().GetMethod("ImportFileAsync", flags)!.Invoke(appearance, [source])!;
        }
        await Import();
        await Rebuild();
        await Check("local photo decoded", "$('photo').naturalWidth===160 && document.body.dataset.scene==='choose'");
        await Js("$('removePhoto').click()");
        var photos = Path.Combine(Paths.DataDir, "wallpaper");
        await Check("remove photo", "!$('photo').hasAttribute('src')", () => !Directory.EnumerateFiles(photos).Any());
        await Import();
        File.WriteAllText(Directory.EnumerateFiles(photos).Single(), "invalid");
        await Rebuild();
        await Check("corrupt photo fallback", "!$('photo').hasAttribute('src') && document.body.dataset.scene==='tide'", () => !Directory.EnumerateFiles(photos).Any());
        // Offline emulation is limited to this local WebView, never the user's network.
        await Home()!.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
        await Home()!.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.emulateNetworkConditions",
            """{"offline":true,"latency":0,"downloadThroughput":-1,"uploadThroughput":-1}""");
        await Js("$('forced').click()");
        await Check("forced preview 30", "$('remaining').textContent==='30:00'", () => pomo.ForcedWanted);
        await Js("$('start').click()");
        await Check("preview forced controls", "$('reset').disabled && $('start').disabled && $('forced').disabled && [...$('modes').children].every(b=>b.disabled)", () => pomo.ForcedLocked && !pomo.BlocksExit && !focus.IsActive);
        await Js("($('reset').click(), $('start').click(), $('forced').click())");
        await Task.Delay(300);
        Assert(pomo.ForcedLocked && pomo.IsRunning && !focus.IsActive, "disabled controls kept timer");
        var stale = Home()!;
        await Rebuild();
        Assert(pomo.ForcedLocked && pomo.IsRunning && stale.IsDisposed, "running session survived a failed home");
        var ack = (long)Read("_ack")!;
        await Js($"chrome.webview.postMessage({{token:location.hash.slice(1),type:'pomo.reset',id:{ack + 1}}})");
        await Task.Delay(100);
        Assert(pomo.ForcedLocked && pomo.IsRunning, "native session rejected reset");
        // Move only this test session past its deadline, without changing the system clock or playing a beep.
        ((IDisposable)Read("_pomoClock")!).Dispose();
        typeof(PomodoroService).GetField("_deadline", flags)!.SetValue(pomo, TimeSpan.Zero);
        session.Tick();
        await Check("work expiry released forced controls", "$('phase').textContent==='小憩' && !$('reset').disabled && !$('forced').disabled",
            () => !pomo.ForcedLocked && !pomo.ForcedWanted && pomo.CompletedCycles == 1 && pomo.CurrentPhase == PomodoroService.Phase.ShortBreak);
        Assert(config.SequenceEqual(File.ReadAllBytes(Paths.ConfigFile)), "config unchanged");
        // Inject duplicate notifications into the real recovery handler. Never terminate a system process.
        Tab("qa1");
        Task Signal(WebView view, Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind kind) =>
            (Task)typeof(WebTabService).GetMethod("HandleFailureAsync", flags)!.Invoke(web,
                [Info("qa1"), view, Read("_hostPanel"), kind])!;
        var unaffected = Info("qa2").View;
        await Signal(browser, Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.RenderProcessExited);
        await Page("qa1", "!!document.getElementById('draft')");
        var rebuilt = Info("qa1").View!;
        Assert(browser.IsDisposed && rebuilt != browser && Info("qa2").View == unaffected, "single renderer recovery isolated");
        var failure = Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.BrowserProcessExited;
        var failedHome = Home()!;
        await Task.WhenAll(Signal(rebuilt, failure), Signal(rebuilt, failure));
        await Page("qa1", "!!document.getElementById('draft')");
        Assert(Visible("qa1") && rebuilt.IsDisposed && web.Tabs.Count(t => t.View != null) == 1,
            "duplicate browser failure notifications recovered active tab only");
        var lastSite = Info("qa1").View!;
        Tab("home");
        var homeRetry = (Button)Read("_retry")!;
        await Wait("browser failure released home and offered retry", () => Task.FromResult(failedHome.IsDisposed && Home() == null && homeRetry.IsVisible));
        homeRetry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Check("home retry preserved recovered site and session", "$('task').value==='目标 A' && $('phase').textContent==='小憩'",
            () => Info("qa1").View == lastSite && !lastSite.IsDisposed);
        if (testBrowserExit)
        {
            // Only the fresh fixture's WebView2 instance, never a browser selected by name.
            var current = Home()!;
            var core = current.CoreWebView2;
            using var process = Process.GetProcessById((int)core.BrowserProcessId);
            using var test = Process.GetCurrentProcess();
            var profile = Path.TrimEndingDirectorySeparator(core.Environment.UserDataFolder);
            Assert(profile.Equals(Path.Combine(Paths.DataDir, "WebViewProfile"), StringComparison.OrdinalIgnoreCase)
                && process.ProcessName.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase)
                && process.StartTime >= test.StartTime && core.BrowserProcessId == lastSite.CoreWebView2.BrowserProcessId,
                "browser belongs to new isolated test profile");
            process.Kill();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Wait("real browser exit exposed retry", () => Task.FromResult(
                !((bool)Read("_homeReady")!) && current.IsDisposed && lastSite.IsDisposed && homeRetry.IsVisible));
            homeRetry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Check("real browser restart restored goal and timer", "$('task').value==='目标 A' && $('phase').textContent==='小憩'",
                () => Home()!.CoreWebView2.BrowserProcessId != process.Id);
            Tab("qa1");
            await Wait("website available after real browser restart", async () => Info("qa1").View?.CoreWebView2 is { } restarted
                && await restarted.ExecuteScriptAsync("!!document.getElementById('draft')") == "true");
            lastSite = Info("qa1").View!;
        }
        var last = Home()!;
        w.Close();
        Assert(last.IsDisposed && lastSite.IsDisposed && !focus.IsActive, "disposed recovered home and site");
        // Simulate a hung runtime in the isolated profile, then retry with a real WebView.
        var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stalled = new WebTabService();
        typeof(WebTabService).GetField("_environmentCreation", flags)!.SetValue(stalled, delay.Task);
        w = new MainWindow(options, new FocusModeService(), stalled)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -15000,
            Top = -15000,
            ShowActivated = false,
            ShowInTaskbar = false
        };
        w.Show();
        var initialGate = Gate();
        try { await initialGate; throw new Exception("Timeout allowed entry"); } catch (InvalidOperationException) { }
        var retry = (Button)Read("_retry")!;
        Assert(calls == 3 && retry.IsVisible && Home() == null && ((TextBlock)Read("_homeStatus")!).Text.Contains("超时"),
            "runtime timeout kept native retry available");
        retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Check("retry restored real WebView with empty new goal", "$('task').value==='' && !$('start').disabled");
        var retried = Home()!;
        delay.SetResult();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert(Home() == retried && !retried.IsDisposed && (bool)Read("_homeReady")!, "late completion kept retried view");
        w.Close();
        var early = new MainWindow(options, new FocusModeService());
        early.ShowActivated = false; early.ShowInTaskbar = false; early.Left = early.Top = -15000;
        early.WindowStartupLocation = WindowStartupLocation.Manual;
        early.Show();
        early.Close();
        await Task.Delay(500);
        Assert(type.GetField("_homeView", flags)!.GetValue(early) == null && !File.Exists(Paths.SessionStateFile),
            "close while initializing and no desktop marker");
    }
}
