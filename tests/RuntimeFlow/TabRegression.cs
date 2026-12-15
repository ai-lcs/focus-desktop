using System.IO;
using System.Reflection;
using focus_desktop.Services;
using Failure = Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind;
using Forms = System.Windows.Forms;

internal sealed class TabRegression : Forms.Form
{
    protected override bool ShowWithoutActivation => true;

    public static int Run()
    {
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "portable.flag"), "");
        using var form = new TabRegression { Opacity = 0, ShowInTaskbar = false };
        var result = 1;
        form.Shown += async (_, _) =>
        {
            try
            {
                await form.VerifyAsync().WaitAsync(TimeSpan.FromSeconds(60));
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { form.Close(); }
        };
        Forms.Application.Run(form);
        return result;
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private async Task VerifyAsync()
    {
        Check(Paths.DataDir == Path.Combine(AppContext.BaseDirectory, "focus-desktop-data"), "profile isolation");
        Paths.EnsureDirectories();
        Console.WriteLine($"TabRegression portable profile: {Paths.DataDir}");
        var study = Directory.CreateDirectory(Path.Combine(Paths.DataDir, "tab-fixtures")).FullName;
        new AppSettings { StudyFolder = study }.Save();
        var path = Path.Combine(study, "local.html");
        File.WriteAllText(path, "<title>Local fixture</title>");
        var url = new Uri(path).AbsoluteUri;
        using var panel = new Forms.Panel { Dock = Forms.DockStyle.Fill };
        Controls.Add(panel);
        using var web = new WebTabService();
        await web.EnsureEnvironmentAsync();
        var a = web.RegisterTab("a", "A", url);
        var b = web.RegisterTab("b", "B", url);
        var idle = web.RegisterTab("idle", "Idle", url);
        Check(panel.Controls.Count == 0, "registration created a browser");

        var first = web.EnsureTabAsync("a", panel);
        Check(!first.IsCompleted && first == web.EnsureTabAsync("a", panel), "creation was not shared");
        var original = panel.Controls[0];
        Check(!original.Visible && web.CloseTab("a"), "pending close failed");
        Check(original.IsDisposed && first.IsCanceled, "pending browser leaked");
        var reopened = web.RegisterTab("a", "New A", url);
        Check(await web.EnsureTabAsync("a", panel) == reopened && a.View == null, "stale instance delivered");
        Check(panel.Controls.Count == 1 && !reopened.View!.Visible, "reopened page was exposed");
        web.Activate("a");
        Console.WriteLine("PASS lazy registration, single-flight, pending close and same-id reopen");

        Forms.Control? failed = null;
        void Fail(object? sender, Forms.ControlEventArgs e)
        {
            failed = e.Control;
            throw new InvalidOperationException("fixture creation failure");
        }
        panel.ControlAdded += Fail;
        try { await web.EnsureTabAsync("b", panel); }
        catch (InvalidOperationException ex) when (ex.Message == "fixture creation failure") { }
        panel.ControlAdded -= Fail;
        Check(failed?.IsDisposed == true && panel.Controls.Count == 1 && b.View == null, "failed control leaked");
        var late = web.EnsureTabAsync("b", panel);
        web.Activate("a");
        await late;
        Check(!b.View!.Visible && reopened.View!.Visible, "background completion changed visibility");
        for (var i = 0; i < 200; i++)
        {
            var tab = i % 2 == 0 ? b : reopened;
            web.Activate(tab.Id);
            Check(tab.View!.Visible && panel.Controls.GetChildIndex(tab.View) == 0, $"wrong front at {i}");
        }
        Check(b.View.Visible, "switching hid a previous page");
        Console.WriteLine("PASS failed creation cleanup and retry, late completion, 200 z-order switches");

        // Inject notifications at the callback boundary without terminating any OS processes.
        var handler = typeof(WebTabService).GetMethod("HandleFailureAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Task Notify(WebTabService.TabInfo tab, Failure kind) =>
            (Task)handler.Invoke(web, [tab, tab.View, panel, kind])!;
        var prompts = 0;
        web.Unresponsive += tab => { if (tab == reopened) prompts++; };
        var beforeA = reopened.View!;
        var beforeB = b.View;
        await Notify(reopened, Failure.RenderProcessUnresponsive);
        Check(prompts == 1 && beforeA == reopened.View, "unresponsive page auto-reloaded");
        await Notify(b, Failure.RenderProcessExited);
        Check(beforeB.IsDisposed && b.View != null && reopened.View == beforeA, "renderer isolation");
        var created = 0;
        panel.ControlAdded += (_, _) => created++;
        await Task.WhenAll(Notify(b, Failure.BrowserProcessExited), Notify(reopened, Failure.BrowserProcessExited));
        Check(created == 1 && beforeA.IsDisposed && idle.View == null && b.View == null, "browser recovery duplicated or warmed idle tab");
        Check(reopened.View!.Visible && panel.Controls.GetChildIndex(reopened.View) == 0, "active page lost");
        await web.EnsureTabAsync("b", panel);
        var recovery = Notify(reopened, Failure.RenderProcessExited);
        web.Activate("b");
        await recovery;
        Check(b.View!.Visible && !reopened.View.Visible, "recovery overrode newer selection");
        Console.WriteLine("PASS simulated unresponsive, renderer exit, duplicate browser exit and selection during recovery");

        Task<WebTabService.TabInfo>? requested = null;
        void OnExit(Failure kind) => requested = web.EnsureTabAsync("idle", panel);
        WebTabService.ProcessFailed += OnExit;
        try { await Notify(b, Failure.BrowserProcessExited); }
        finally { WebTabService.ProcessFailed -= OnExit; }
        Check(await requested! == idle && idle.View != null && !idle.View.Visible && b.View!.Visible,
            "pending creation lost or stole focus across browser restart");
        Console.WriteLine("PASS browser restart while another creation is pending");

        var pending = web.EnsureTabAsync("a", panel);
        web.Dispose();
        Check(pending.IsCanceled && panel.Controls.Count == 0 && web.Tabs.Count == 0, "shutdown leaked tabs");
        Console.WriteLine("PASS shutdown during creation");
    }
}
