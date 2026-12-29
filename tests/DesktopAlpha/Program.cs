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
        if (args is ["--startup-child"]) return LayoutChecks.RunStartupChild();
        // The test apphost doubles as a short-lived child. Never touch the shell.
        if (args is ["--watchdog", _, _, var id] && id.StartsWith("test-"))
        {
            using var ready = EventWaitHandle.OpenExisting("FocusDesk.Ready." + id);
            using var finish = EventWaitHandle.OpenExisting("FocusDesk.TestFinish." + id);
            ready.Set();
            return finish.WaitOne(TimeSpan.FromSeconds(10)) ? 0 : 1;
        }
        if (args is ["--recovery-checks"])
        {
            if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "focus-desktop-data"))) return 2;
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "portable.flag"), "");
            if (Paths.DataDir != Path.Combine(AppContext.BaseDirectory, "focus-desktop-data")) return 2;
            return RecoveryChecks.Run();
        }
        if (args.Length != 1 || Directory.Exists(Path.Combine(AppContext.BaseDirectory, "focus-desktop-data")))
            throw new Exception("Use a fresh desktop test build and evidence directory.");
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "portable.flag"), "");
        if (Paths.DataDir != Path.Combine(AppContext.BaseDirectory, "focus-desktop-data"))
            throw new Exception("Tests require the isolated portable product.");
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var xml = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ProductApp.xaml"));
        System.Xml.Linq.XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var resources = new System.Xml.Linq.XElement(p + "ResourceDictionary",
            new System.Xml.Linq.XAttribute(System.Xml.Linq.XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2006/xaml"),
            xml.Root!.Element(p + "Application.Resources")!.Elements());
        app.Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(resources.ToString());
        app.Startup += async (_, _) =>
        {
            try
            {
                if (args[0] == "--startup-layout")
                {
                    await LayoutChecks.CheckStartupLayoutAsync(Check);
                    await LayoutChecks.CheckStartupChildAsync(Check);
                }
                else await Run(Path.GetFullPath(args[0])).WaitAsync(TimeSpan.FromSeconds(90));
                app.Shutdown();
            }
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
        Paths.EnsureDirectories();
        File.WriteAllText(Path.Combine(Paths.DataDir, "setup_done.flag"), DateTimeOffset.Now.ToString("O"));
        Check(!FirstRunSetup.IsSetupComplete(), "a 2.x marker never triggers automatic 3.0 takeover");
        Check(AppOptions.IsProductLaunch([]) && AppOptions.IsProductLaunch(["--configure"])
            && AppOptions.IsProductLaunch(["--restore"]) && AppOptions.IsProductLaunch(["--first-run-if-needed"])
            && !AppOptions.IsProductLaunch(["--preview"]) && !AppOptions.IsProductLaunch(["--bad"])
            && !AppOptions.IsProductLaunch(["--restore", "--configure"]), "reject unexpected or ambiguous product switches");
        Check(!new AppSettings { StudyFolder = Path.Combine(root, "missing") }.CanStartDesktop(),
            "missing study folder requires repair before entry");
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

        var assets = Directory.CreateDirectory(Path.Combine(Paths.DataDir, "assets"));
        File.Copy(Path.Combine(root, "sites.png"), Path.Combine(assets.FullName, "old.png"));
        var appearance = new HomeAppearance();
        var appearancePath = Path.Combine(Paths.DataDir, "appearance.json");
        await appearance.ImportLegacyAsync(@"..\assets\old.png");
        Check(!File.Exists(appearancePath), "legacy wallpaper rejects paths outside the asset name");
        await appearance.ImportLegacyAsync("old.png");
        Check(File.Exists(appearancePath) && File.Exists(Path.Combine(assets.FullName, "old.png")),
            "legacy wallpaper imported without moving the original");
        appearance.Remove();
        await appearance.ImportLegacyAsync("old.png");
        Check(!Directory.EnumerateFiles(Path.Combine(Paths.DataDir, "wallpaper")).Any(),
            "clearing a wallpaper overrides legacy import");

        ExternalAppCatalog.EnsurePortableSettingsShortcut();
        Check(File.Exists(Paths.SettingsShortcut), "portable configuration shortcut generated");
        var focus = new FocusModeService();
        var web = new WebTabService();
        var fixturePath = Path.Combine(root, "SidebarFixture.exe");
        var fixture = new ExternalAppEntry
        {
            Kind = ExternalAppEntry.ExecutableKind, DisplayName = "侧栏测试", ExecutablePath = fixturePath,
            Id = ExternalAppEntry.CreateWin32StableId(fixturePath, null, null)
        };
        cfg.ExternalApps = Enumerable.Range(0, 24).Select(i =>
        {
            var path = i switch
            {
                0 => fixturePath,
                1 => Path.Combine(Environment.SystemDirectory, "notepad.exe"),
                2 => Path.Combine(Environment.SystemDirectory, "calc.exe"),
                _ => Path.Combine(root, $"App{i}.exe")
            };
            var name = i switch { 0 => "学习笔记", 1 => "记事本", 2 => "计算器", 3 => "Visual Studio Code", 4 => "阅读器", 5 => "词典", _ => $"侧栏测试 {i}" };
            return new ExternalAppEntry { DisplayName = name, Kind = fixture.Kind, ExecutablePath = path,
                Id = ExternalAppEntry.CreateWin32StableId(path, null, null), Order = i };
        }).ToList();
        cfg.Save();
        appearance.Update(System.Text.Json.JsonSerializer.SerializeToElement(new
            { scene = "stars", frost = 26, shade = 48, showTask = true, showQuote = true }));
        var main = new MainWindow(AppOptions.Parse([]), focus, web, cfg);
        Check(main.Title == "Focus Desk", "product window title");
        main.WindowState = WindowState.Normal;
        main.Width = 1200;
        main.Height = 720;
        main.ConfigureDock(cfg, false);
        var startupBars = Field<object>(main, "_bars");
        var initialApp = Field<Dictionary<string, Button>>(startupBars, "_apps")[fixture.Id];
        var initialTab = Field<StackPanel>(startupBars, "_fixed").Children[0];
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
        main.WindowState = WindowState.Minimized;
        Check(!main.CanEnterDesktop, "minimized window blocks entry");
        main.WindowState = WindowState.Normal;
        await Task.Delay(150);
        var home = (Microsoft.Web.WebView2.WinForms.WebView2)typeof(MainWindow).GetField("_homeView", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        Check(await home.ExecuteScriptAsync("!document.getElementById('softwareManager').disabled && document.querySelectorAll('#removalList .remove').length === 24") == "true", "software removal available");
        Check(await home.ExecuteScriptAsync("document.body.matches('.native.integrated') && document.querySelector('#forced').disabled && document.querySelector('#start').disabled && !document.querySelector('#modes button:enabled')") == "true",
            "native layout and focus controls guarded in login preparation");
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
        var dock = new DockWindow(main, focus, [fixture, cfg.ExternalApps[3]], keyboard, false);
        var navigation = main.MainLayout.Children.Cast<UIElement>().ToArray();
        var homeSize = home.Size;
        bool inlineUntilReady = false;
        dock.SourceInitialized += (_, _) => inlineUntilReady = main.CanEnterDesktop
            && !main.DesktopNavigationDetached && home.Size == homeSize && navigation.All(main.MainLayout.Children.Contains);
        try
        {
            Check(dock.TryShowDock(false), "show native bars without AppBar");
            Check(inlineUntilReady, "keep home and inline navigation intact while creating the bar windows");
            await Task.Delay(250);
            Check(dock.IsNavigationShown && main.DesktopNavigationDetached && main.CanEnterDesktop, "software rail with detached exit");
            var rail = Field<Dictionary<string, Button>>(Field<object>(main, "_bars"), "_apps");
            var software = rail[fixture.Id];
            Check(software.IsVisible && Window.GetWindow(software) == dock
                && System.Windows.Automation.AutomationProperties.GetAutomationId(software) == "app_" + fixture.Id,
                "configured app is on the detached product sidebar");
            var railPanel = (DockPanel)((Grid)dock.Content).Children.OfType<DockPanel>().Single();
            var scroll = railPanel.Children.OfType<ScrollViewer>().Single();
            var clock = Field<TextBlock>(Field<object>(main, "_bars"), "_clock");
            var timeY = clock.TranslatePoint(new System.Windows.Point(), dock).Y;
            Check(!rail.ContainsKey("") && rail.Count == cfg.ExternalApps.Count
                && software.TranslatePoint(new System.Windows.Point(), dock).Y - timeY < 60,
                "software list begins directly below the pinned clock");
            Check(initialApp == software && initialTab == Field<StackPanel>(startupBars, "_fixed").Children[0],
                "reuse both bars from startup through wallpaper, icon loading and transfer");
            Check(await home.ExecuteScriptAsync("document.body.dataset.scene === 'stars' && getComputedStyle(document.body).visibility === 'visible' && performance.getEntriesByType('resource').some(e => e.name.endsWith('stars.webp'))") == "true",
                "first desktop uses the saved wallpaper");
            var topBar = System.Windows.Application.Current.Windows.OfType<TopBarWindow>().Single();
            Check(dock.Background is ImageBrush railImage && topBar.Background is ImageBrush topImage &&
                railImage.Viewbox.Width < 0.2 && topImage.Viewbox.Height < 0.2 && railImage.Viewbox.Top == topImage.Viewbox.Bottom,
                "detached bars keep their original wallpaper slices");
            await Capture(dock, "sidebar");
            Check(((StackPanel)scroll.Content).Parent == scroll, "drag can reach the scroll viewport");
            scroll.ScrollToBottom();
            dock.UpdateLayout();
            Check(scroll.VerticalOffset > 0 && clock.TranslatePoint(new System.Windows.Point(), dock).Y == timeY,
                "scrolling software keeps clock pinned");
            scroll.ScrollToTop();
            dock.UpdateLayout();
            var tabCount = web.Tabs.Count;
            var bars = Field<object>(main, "_bars");
            var tabs = Field<StackPanel>(bars, "_fixed");
            var firstTab = tabs.Children[0];
            var contentHeight = main.MainLayout.RowDefinitions[2].ActualHeight;
            Click(software);
            main.UpdateLayout();
            Check(main.MainLayout.RowDefinitions[2].ActualHeight == contentHeight
                && Window.GetWindow(Field<TextBlock>(main, "_softwareNotice")) == dock,
                "software notices keep the workspace size stable");
            var send = Field<Action<string, string>>(bars, "_send");
            Check(Field<TextBlock>(main, "_softwareNotice").Text.Contains("进入专注模式")
                && !focus.IsActive && web.Tabs.Count == tabCount, "sidebar click before takeover reports restriction without adding a tab");
            Check(main.MainLayout.ColumnDefinitions[0].ActualWidth == 0 && main.MainLayout.RowDefinitions[0].ActualHeight == 0,
                "detached navigation leaves no duplicate inset");
            send("tab", "files");
            var document = Path.Combine(cfg.StudyFolder, "reader.txt");
            File.WriteAllLines(document, Enumerable.Repeat("保留阅读进度", 200));
            typeof(MainWindow).GetMethod("OpenFile", hidden)!.Invoke(main, [document]);
            var reader = web.Tabs.Single(t => t.Id.StartsWith("pdf-"));
            for (int i = 0; i < 100 && reader.View?.Visible != true; i++) await Task.Delay(50);
            var page = reader.View!;
            Check(await page.ExecuteScriptAsync("window.scrollTo(0,450); window.scrollY") == "450", "reader scrolled before opening settings");
            var windows = Field<ExternalAppWindowService>(dock, "_windows");
            var intent = windows.BeginIntent(fixture.Id);
            var add = Field<Button>(bars, "_add");
            Click(add);
            var sitePopup = Field<System.Windows.Controls.Primitives.Popup>(main, "_siteMenu");
            Check(sitePopup.IsOpen && sitePopup.PlacementTarget == add && windows.IsCurrentIntent(intent)
                && Field<string>(main, "_activeTab") == reader.Id, "opening plus menu leaves external selection and reader untouched");
            sitePopup.IsOpen = false;
            await Task.Delay(100);
            Check(windows.IsCurrentIntent(intent) && page.Visible && reader.View == page
                && await page.ExecuteScriptAsync("window.scrollY") == "450", "dismiss plus menu without switching or resetting scroll");
            // Exercise a real menu selection without navigating to a public website.
            var target = web.Tabs[4];
            web.CloseTab(target.Id);
            web.RegisterTab(target.Id, target.Title, new Uri(document).AbsoluteUri);
            Click(add);
            sitePopup = Field<System.Windows.Controls.Primitives.Popup>(main, "_siteMenu");
            var siteCard = (StackPanel)((Border)sitePopup.Child).Child;
            var choices = (StackPanel)siteCard.Children.OfType<ScrollViewer>().Single().Content;
            Click((Button)choices.Children[4]);
            Check(!sitePopup.IsOpen && !windows.IsCurrentIntent(intent) && Field<string>(main, "_activeTab") == target.Id,
                "choosing a site switches to the selected tab");
            send("tab", "files");
            async Task TestSettings()
            {
                await Task.Delay(150);
                var settings = main.OwnedWindows.OfType<Window>().Single(w => w.Title == "桌面设置");
                try
                {
                    var host = (System.Windows.Forms.Integration.WindowsFormsHost)settings.Content;
                    var panel = (Microsoft.Web.WebView2.WinForms.WebView2)host.Child;
                    for (int i = 0; i < 100; i++)
                    {
                        if (panel.CoreWebView2 != null && await panel.ExecuteScriptAsync("document.querySelector('#prefs')?.open") == "true") break;
                        await Task.Delay(50);
                    }
                    Check(Field<string>(main, "_activeTab") == reader.Id && page.Visible, "settings preserves reader page");
                    Check(await panel.ExecuteScriptAsync("document.querySelector('#prefs').open && document.querySelector('#settingsPath').textContent.includes('Focus Desk 设置')") == "true",
                        "settings shows the full configuration shortcut");
                    await Task.Delay(180);
                    await using (var shot = File.Create(Path.Combine(root, "appearance.png")))
                        await panel.CoreWebView2!.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, shot);
                    Check(Math.Abs(settings.Left - dock.Left - dock.ActualWidth - 18) < 2
                        && Math.Abs(settings.Top + settings.ActualHeight - dock.Top - dock.ActualHeight + 18) < 2,
                        "settings anchored to bottom left beside rail");
                    await panel.ExecuteScriptAsync("document.querySelector('#softwareManager').click(); document.querySelector('#removalList .remove').click()");
                    Check(AppSettings.LoadOrDefault().ExternalApps?.Count == 24, "removal requires confirmation");
                    await Task.Delay(250);
                    await using (var shot = File.Create(Path.Combine(root, "settings.png")))
                        await panel.CoreWebView2!.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, shot);
                    Check(Math.Abs(settings.Top + settings.ActualHeight - dock.Top - dock.ActualHeight + 18) < 2,
                        "software list keeps the same bottom anchor");
                    await panel.ExecuteScriptAsync("document.querySelector('#removalList .cancel').click()");
                    Check(await panel.ExecuteScriptAsync("!document.querySelector('.confirming')") == "true", "cancel removal");
                    await panel.ExecuteScriptAsync("const btn = document.querySelector('#removalList .remove'); btn.click(); btn.click()");
                    await Task.Delay(250);
                    var saved = AppSettings.LoadOrDefault();
                    Check(!rail.ContainsKey(fixture.Id) && saved.ExternalApps?.Count == 23 && saved.FocusQuote == cfg.FocusQuote,
                        "removal persists and immediately refreshes the rail");
                    static void FocusWindow(Window window) =>
                        System.Windows.Automation.AutomationElement.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle).SetFocus();
                    FocusWindow(settings);
                    await Task.Delay(120);
                    Check(settings.IsActive, "settings accepts focus");
                    FocusWindow(main);
                    page.Focus();
                    await Task.Delay(160);
                    Check(!settings.IsVisible, "returning focus to the reader dismisses settings");
                    try { main.RemoveSoftware(fixture.Id); throw new Exception("stale ID accepted"); }
                    catch (InvalidOperationException) { }
                }
                finally { if (settings.IsVisible) settings.Close(); }
            }
            var testSettings = TestSettings();
            send("settings", "");
            await testSettings;
            Check(page.Visible && reader.View == page && await page.ExecuteScriptAsync("window.scrollY") == "450",
                "closing settings preserves the live browser and scroll position");
            var reorder = ((PreviewBars)bars).Reorder!;
            var original = web.Tabs.ToArray();
            reorder(true, 0, 3);
            var persisted = AppSettings.LoadOrDefault();
            Check(web.Tabs[3] == original[0] && web.Tabs[0] == original[1] && persisted.Sites![3].Id == cfg.Sites![0].Id,
                "web order persisted without recreating tabs");
            reorder(false, 0, 5);
            persisted = AppSettings.LoadOrDefault();
            Check(persisted.ExternalApps![5].Id == cfg.ExternalApps[1].Id && persisted.ExternalApps[5].Order == 5 &&
                persisted.ExternalApps.Count == 23 && rail.Count == 23 && !rail.ContainsKey(fixture.Id),
                "app order persisted without adding or restoring removed software");
            Check(Field<string>(main, "_activeTab") == reader.Id && page.Visible && await page.ExecuteScriptAsync("window.scrollY") == "450",
                "both reorders keep the reader and scroll position");
            // A late controller failure and a background close must not cancel a newer app selection.
            var waiting = web.Tabs[0];
            var creation = waiting.Creation = new(TaskCreationOptions.RunContinuationsAsynchronously);
            send("tab", waiting.Id);
            var newer = windows.BeginIntent(cfg.ExternalApps[3].Id);
            creation.SetException(new InvalidOperationException("Simulated controller failure"));
            waiting.Creation = null;
            await Task.Delay(120);
            var stayed = windows.IsCurrentIntent(newer) && Field<string>(main, "_activeTab") == waiting.Id;
            var closing = windows.BeginIntent(cfg.ExternalApps[3].Id);
            send("close", web.Tabs[1].Id);
            Console.WriteLine($"Selection after late failure={stayed}, after background close={windows.IsCurrentIntent(closing)}");
            Check(stayed && Field<Button>(main, "_retryTab").IsVisible, "late browser failure offers retry without switching away");
            Check(windows.IsCurrentIntent(closing), "closing a background tab leaves the app selection alone");
            send("close", waiting.Id);
            Check(windows.IsCurrentIntent(closing), "closing the page behind an app preserves the newer selection");
            main.UpdateLayout();
            firstTab = tabs.Children[0];
            var topHome = ((DockPanel)((Border)firstTab).Child).Children.OfType<Button>().Single();
            Click(topHome);
            await Task.Delay(100);
            Check(home.Visible && Field<string>(main, "_activeTab") == "home", "top home button returns to the desktop");
            Check(await home.ExecuteScriptAsync("document.querySelectorAll('#removalList .remove').length") == "23",
                "home settings reflect removal in detached settings");
            send("settings", "");
            await Task.Delay(100);
            Check(await home.ExecuteScriptAsync("document.querySelector('#prefs').open") == "true", "inline preferences open on home");
            await home.ExecuteScriptAsync("document.querySelector('#prefs').dispatchEvent(new PointerEvent('pointerdown', {clientX:innerWidth-1,clientY:0}))");
            Check(await home.ExecuteScriptAsync("!document.querySelector('#prefs').open") == "true", "outside press dismisses inline preferences");
            Check(ReferenceEquals(firstTab, tabs.Children[0]), "keep navigation controls on page switches");
            await Capture(System.Windows.Application.Current.Windows.OfType<TopBarWindow>().Single(), "topbar");
            Check(dock.IsVisible && dock.Content is FrameworkElement { IsVisible: true } && main.CanEnterDesktop, "fixed rail keeps exit");
        }
        finally { dock.ReleaseAppBar(); dock.Close(); }
        Check(!main.DesktopNavigationDetached && dock.IsAppBarReleased, "release detached controls");
        main.UpdateLayout();
        Check(navigation.All(main.MainLayout.Children.Contains) && main.CanEnterDesktop
            && Math.Abs(main.MainLayout.ColumnDefinitions[0].ActualWidth - 88) < 1
            && Math.Abs(main.MainLayout.RowDefinitions[0].ActualHeight - 52) < 1,
            "software rail and exit restored after release");

        await LayoutChecks.CheckWindowsAsync(main, Check);
        var timer = main.CurrentSession.Pomodoro;
        timer.SetPreviewMode(false);
        timer.ToggleForcedFocus();
        timer.Start();
        typeof(MainWindow).GetMethod("ActivateTab", hidden)!.Invoke(main, [web.Tabs.Single(t => t.Id.StartsWith("pdf-")).Id]);
        var dialog = new ExitWindow(cfg.ExitPhrase) { Owner = main };
        Exception? failure = null;
        dialog.Loaded += async (_, _) =>
        {
            try
            {
                await Capture(dialog, "forced-focus");
                Check(timer.BlocksExit && !dialog.InputBox.IsEnabled && !dialog.ConfirmButton.IsEnabled, "forced focus blocks confirmation");
                Check(dialog.SessionStatus.Text.Contains("剩余") && dialog.SessionStatus.Text.Contains("强制专注"), "live exit countdown");
                var reader = web.Tabs.Single(t => t.Id.StartsWith("pdf-")).View!;
                Check(reader.Visible && await reader.ExecuteScriptAsync("window.scrollY") == "450", "exit dialog preserves reading position");
                main.CurrentSession.ToggleFree();
                focus.Recover();
                Check(!ForcedFocus.Active && !timer.ForcedWanted && !timer.IsRunning && timer.CurrentPhase == PomodoroService.Phase.Idle
                    && dialog.InputBox.IsEnabled && dialog.ConfirmButton.IsEnabled && main.CurrentSession.FreeRunning,
                    "simulated rollback unlocks open dialog and preserves free timer");
                main.CurrentSession.ResetFree();
                timer.ToggleForcedFocus();
                timer.Start();
                Check(!timer.BlocksExit && dialog.InputBox.IsEnabled, "recovery returns to preview");
                timer.SetPreviewMode(false);
                timer.ToggleForcedFocus();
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
        foreach (var entry in AppSettings.LoadOrDefault().ExternalApps!) main.RemoveSoftware(entry.Id);
        Check(AppSettings.LoadOrDefault().ExternalApps?.Count == 0 && main.CanEnterDesktop, "empty sidebar retains desktop navigation");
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
