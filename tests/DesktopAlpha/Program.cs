using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using focus_desktop;
using focus_desktop.Services;
using Button = System.Windows.Controls.Button;

internal static class AlphaChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    [STAThread]
    static int Main(string[] args)
    {
        // The test apphost doubles as a short-lived child. Never touch the shell.
        if (args is ["--watchdog", _, _, var id] && id.StartsWith("test-"))
        {
            using var ready = EventWaitHandle.OpenExisting("FocusDesk.Ready." + id);
            using var finish = EventWaitHandle.OpenExisting("FocusDesk.TestFinish." + id);
            ready.Set();
            return finish.WaitOne(TimeSpan.FromSeconds(10)) ? 0 : 1;
        }
        if (args.Length != 1 || Paths.DataDir != Path.Combine(AppContext.BaseDirectory, "alpha-data")
            || Directory.Exists(Paths.DataDir)) throw new Exception("Use a fresh Alpha test build and evidence directory.");
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var xml = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ProductApp.xaml"));
        System.Xml.Linq.XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var resources = new System.Xml.Linq.XElement(p + "ResourceDictionary",
            new System.Xml.Linq.XAttribute(System.Xml.Linq.XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2006/xaml"),
            xml.Root!.Element(p + "Application.Resources")!.Elements());
        app.Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(resources.ToString());
        app.Startup += async (_, _) =>
        {
            try { await Run(Path.GetFullPath(args[0])).WaitAsync(TimeSpan.FromSeconds(90)); app.Shutdown(); }
            catch (Exception ex) { Console.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }

    // No focus entry, ownership lease, shell registration, keyboard interception or system cleanup.
    static async Task Run(string root)
    {
        Directory.CreateDirectory(root);
        LayoutChecks.Run(Check);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(FrameworkElement window, string name)
        {
            await Task.Delay(200);
            window.UpdateLayout();
            var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(root, name + ".png"));
            encoder.Save(file);
        }

        Check(AppOptions.Parse(["--configure"]).Configure && AppOptions.Parse(["--restore"]).Restore, "separate switches");
        var wizard = new SetupWizard(new AppSettings { Configured = false }, null);
        AppSettings? saved = null;
        wizard.Completed += config => saved = config;
        wizard.Show();
        wizard.FolderBox.Text = Paths.DataDir;
        Click(wizard.PrimaryButton);
        Check(wizard.FolderError.IsVisible, "reject data folder");
        wizard.FolderBox.Text = Path.Combine(root, "study");
        Click(wizard.PrimaryButton);
        wizard.CustomTitleBox.Text = "学习资料";
        wizard.CustomUrlBox.Text = "https://example.org/";
        Click(wizard.AddSiteButton);
        await Capture(wizard, "sites");
        Check(wizard.CustomTitleBox.Text == "" && wizard.CustomListPanel.Children.Count > 1, "add website");
        Button ActionOnSite(int row, string label) =>
            ((DockPanel)wizard.CustomListPanel.Children[row]).Children.OfType<Button>().Single(b => Equals(b.Content, label));
        var last = wizard.CustomListPanel.Children.Count - 1;
        Click(ActionOnSite(last, "编辑"));
        wizard.CustomTitleBox.Text = "学习资料库";
        Click(wizard.AddSiteButton);
        Click(ActionOnSite(last, "上移"));
        Check(((DockPanel)wizard.CustomListPanel.Children[last - 1]).Children.OfType<TextBlock>()
            .Single().Text.Contains("学习资料库"), "edit and reorder custom website");
        Click(ActionOnSite(last - 1, "下移"));
        Click(wizard.PrimaryButton);
        wizard.QuoteBox.Text = "一段安静的学习时间";
        wizard.ExitPhraseBox.Text = "完成学习";
        Click(wizard.BackButton);
        Click(wizard.PrimaryButton);
        Click(wizard.PreviewButton);
        Check(wizard.DraftPreview.IsVisible && wizard.PreviewQuote.Text.Contains("安静"), "back and preview retain draft");
        Click(wizard.ReturnButton);
        Click(wizard.PrimaryButton);
        await Capture(wizard, "software");
        Check(wizard.Step4Panel.IsVisible && !AppSettings.Exists(), "four steps before commit");
        Click(wizard.SkipAppsButton);
        if (saved == null) throw new Exception(wizard.ExternalAppsError.Text + wizard.FolderError.Text);
        Check(saved.ExternalAppsConfirmed == true && saved.ExternalApps?.Count == 0 && !FirstRunSetup.IsSetupComplete(),
            "empty software committed without focus marker");
        var cfg = AppSettings.LoadOrDefault(out var status);
        Check(status == AppSettings.ConfigLoadStatus.Valid && cfg.FocusQuote == wizard.QuoteBox.Text
            && cfg.Sites?.Last().Title == "学习资料库", "reload settings");
        var bytes = File.ReadAllBytes(Paths.ConfigFile);
        var edit = new SetupWizard(cfg, null);
        edit.Show();
        edit.QuoteBox.Text = "取消此修改";
        edit.Close();
        Check(File.ReadAllBytes(Paths.ConfigFile).SequenceEqual(bytes), "cancel preserves config bytes");
        edit = new SetupWizard(cfg, null);
        edit.Show();
        Click(edit.PrimaryButton);
        Click(edit.PrimaryButton);
        edit.QuoteBox.Text = "潮汐之间，专心学习";
        Click(edit.PrimaryButton);
        Click(edit.SkipAppsButton);
        cfg = AppSettings.LoadOrDefault();
        Check(cfg.FocusQuote == "潮汐之间，专心学习" && cfg.Sites?.Last().Title == "学习资料库", "reconfigure existing profile");

        var focus = new FocusModeService();
        var web = new WebTabService();
        var main = new MainWindow(AppOptions.Parse([]), focus, web, cfg);
        main.WindowState = WindowState.Normal;
        main.Width = 1200;
        main.Height = 720;
        main.ConfigureDock(cfg, false);
        main.Show();
        await main.PrepareDesktopAsync(false);
        int calls = 0;
        await main.EnterWhenReadyAsync(() => { calls++; return Task.CompletedTask; });
        var header = main.MainLayout.Children.OfType<Grid>().First(g => Grid.GetRow(g) == 0 && g.IsVisible);
        header.IsEnabled = false;
        try { await main.EnterWhenReadyAsync(() => { calls++; return Task.CompletedTask; }); }
        catch (InvalidOperationException) { }
        Check(calls == 1 && !main.CanEnterDesktop, "disabled native exit blocks entry");
        header.IsEnabled = true;
        Check(calls == 1 && main.CanEnterDesktop && !focus.IsActive && web.Tabs.Count <= 5, "unlocked login and native exit ready");
        var home = (Microsoft.Web.WebView2.WinForms.WebView2)typeof(MainWindow).GetField("_homeView", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        Check(await home.ExecuteScriptAsync("document.getElementById('softwareManager').disabled") == "true", "software settings frozen");
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, hidden)!.GetValue(owner)!;
        typeof(MainWindow).GetMethod("ShowNewTabMenu", hidden)!.Invoke(main, null);
        var menu = Field<System.Windows.Controls.Primitives.Popup>(main, "_siteMenu");
        await Capture((FrameworkElement)menu.Child, "sites-menu");
        Check(menu.IsOpen && menu.Child is Border { ActualWidth: 290 }, "site menu card");
        var card = (StackPanel)((Border)menu.Child).Child;
        var rows = (StackPanel)((ScrollViewer)card.Children[card.Children.Count - 1]).Content;
        Check(rows.Children.OfType<Button>().Count(b => b.IsEnabled) == 5
            && !rows.Children[rows.Children.Count - 1].IsEnabled, "full menu allows switching only to open sites");
        menu.IsOpen = false;
        var controls = Field<SystemControls>(main, "_systemControls");
        foreach (var (index, field, name) in new[] { (1, "_light", "brightness"), (0, "_volume", "volume") })
        {
            Click((Button)controls.Launchers.Children[index]);
            var popup = Field<System.Windows.Controls.Primitives.Popup>(controls, "_popup");
            await Task.Delay(500);
            await Capture((FrameworkElement)popup.Child, name);
            Check(Field<Slider>(controls, field) is { IsVisible: true, Orientation: System.Windows.Controls.Orientation.Horizontal,
                ActualWidth: > 160 } && popup.Child is Border { ActualHeight: < 180 }, name + " horizontal slider");
            controls.Close();
        }
        using var keyboard = new KeyboardGuardService();
        var dock = new DockWindow(main, focus, [], keyboard, false);
        var navigation = main.MainLayout.Children.Cast<UIElement>().ToArray();
        try
        {
            Check(dock.TryShowDock(false), "show native bars without AppBar");
            await Task.Delay(250);
            Check(dock.IsNavigationShown && main.DesktopNavigationDetached && main.CanEnterDesktop, "empty rail with detached exit");
            Check(main.MainLayout.ColumnDefinitions[0].ActualWidth == 0 && main.MainLayout.RowDefinitions[0].ActualHeight == 0,
                "detached navigation leaves no duplicate inset");
            await Capture(System.Windows.Application.Current.Windows.OfType<TopBarWindow>().Single(), "topbar");
            Check(dock.IsVisible && dock.Content is FrameworkElement { IsVisible: true } && main.CanEnterDesktop, "fixed rail keeps exit");
        }
        finally { dock.ReleaseAppBar(); dock.Close(); }
        Check(!main.DesktopNavigationDetached && dock.IsAppBarReleased, "release detached controls");
        main.UpdateLayout();
        Check(navigation.All(main.MainLayout.Children.Contains) && main.CanEnterDesktop
            && Math.Abs(main.MainLayout.ColumnDefinitions[0].ActualWidth - 88) < 1
            && Math.Abs(main.MainLayout.RowDefinitions[0].ActualHeight - 52) < 1,
            "empty rail and exit restored after release");

        await LayoutChecks.CheckWindowsAsync(main, Check);
        var timer = main.CurrentSession.Pomodoro;
        timer.SetPreviewMode(false);
        timer.ToggleHardFocus();
        timer.Start();
        var dialog = new ExitWindow(cfg.ExitPhrase) { Owner = main };
        Exception? failure = null;
        dialog.Loaded += async (_, _) =>
        {
            try
            {
                await Capture(dialog, "hard-focus");
                Check(timer.BlocksExit && !dialog.InputBox.IsEnabled && !dialog.ConfirmButton.IsEnabled, "hard focus blocks confirmation");
                Check(dialog.SessionStatus.Text.Contains("剩余"), "live exit countdown");
                main.CurrentSession.ToggleFree();
                focus.Recover();
                Check(!HardFocus.Active && !timer.HardWanted && !timer.IsRunning && timer.CurrentPhase == PomodoroService.Phase.Idle
                    && dialog.InputBox.IsEnabled && dialog.ConfirmButton.IsEnabled && main.CurrentSession.FreeRunning,
                    "simulated rollback unlocks open dialog and preserves free timer");
                main.CurrentSession.ResetFree();
                timer.ToggleHardFocus();
                timer.Start();
                Check(!timer.BlocksExit && dialog.InputBox.IsEnabled, "recovery returns to preview");
                timer.SetPreviewMode(false);
                timer.ToggleHardFocus();
                timer.Start();
                Check(timer.BlocksExit && !dialog.InputBox.IsEnabled, "fresh explicit start locks again");
                typeof(PomodoroService).GetField("_deadline", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timer, TimeSpan.Zero);
                await Task.Delay(1300);
                Check(!timer.BlocksExit && dialog.InputBox.IsEnabled && dialog.ConfirmButton.IsEnabled
                    && !dialog.SessionStatus.Text.Contains("剩余"), "simulated work deadline releases exit");
                dialog.InputBox.Text = "错误";
                Click(dialog.ConfirmButton);
                Check(dialog.ErrorText.Text.Contains("不一致"), "reject wrong phrase");
                dialog.InputBox.Text = cfg.ExitPhrase;
                await Capture(dialog, "exit");
                Click(dialog.ConfirmButton);
            }
            catch (Exception ex) { failure = ex; dialog.Close(); }
        };
        bool? result = dialog.ShowDialog();
        if (failure != null) throw failure;
        Check(result == true, "accept Chinese phrase");
        main.Close();

        var owner = new RecoverySessionSnapshot(true, "session", 41, 2);
        bool cleaned = false;
        bool Recover(bool taskbar, bool bars) => DesktopSessionRecoveryProtocol.TryRunWatchdogRecovery(
            () => owner, "session", 41, 2, (_, _) => true, () => taskbar, _ => bars, _ => cleaned = true);
        Check(!Recover(false, true) && !Recover(true, false) && !cleaned, "simulated failures retain marker");
        Check(Recover(true, true) && cleaned, "simulated complete recovery");
        Check(!File.Exists(Paths.SessionStateFile) && !FirstRunSetup.IsSetupComplete(), "no real session or setup marker");
        Check(!RecoveryService.MatchesWatchdogParent("bad", 41, 2), "reject watchdog without an owner record");
        var id = "test-" + Guid.NewGuid().ToString("N");
        using var finish = new EventWaitHandle(false, EventResetMode.ManualReset, "FocusDesk.TestFinish." + id);
        var appDispatcher = System.Windows.Application.Current.Dispatcher;
        var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await WatchdogService.LaunchConfirmedAsync(id, () => exited.TrySetResult(appDispatcher.CheckAccess()));
            finish.Set();
            Check(await exited.Task.WaitAsync(TimeSpan.FromSeconds(5)) && !WatchdogService.IsRunning,
                "unexpected watchdog exit delivered on UI thread");
        }
        finally { WatchdogService.Stop(); }
        FirstRunSetup.CompleteSetup();
        Check(FirstRunSetup.IsSetupComplete() && AppSettings.LoadOrDefault().IsConfigured(), "successful setup state survives reload");
        FirstRunSetup.ResetCompletion();
        File.WriteAllText(Paths.ConfigFile, "{");
        AppSettings.LoadOrDefault(out status);
        Check(status == AppSettings.ConfigLoadStatus.Corrupt && File.ReadAllText(Paths.ConfigFile) == "{", "preserve corrupt file");
    }
}
