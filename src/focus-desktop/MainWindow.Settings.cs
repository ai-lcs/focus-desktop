#if FULL_DESKTOP
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using System.Windows.Media;
using focus_desktop.Services;
using WebView = Microsoft.Web.WebView2.WinForms.WebView2;

namespace focus_desktop;

public partial class MainWindow
{
    private object SettingsInfo() => new
    {
        shortcut = File.Exists(Paths.SettingsShortcut) ? Paths.SettingsShortcut : "focus-desktop.exe --configure",
        apps = _softwareEntries.Select(e => new { e.Id, e.DisplayName })
    };

    // A separate HWND keeps the active WebView, file reader or external app in place.
    private async void ShowSettingsDialog()
    {
        using var view = new WebView { DefaultBackgroundColor = System.Drawing.Color.FromArgb(12, 34, 53) };
        using var host = new WindowsFormsHost { Child = view };
        var rail = _bars.Sidebar;
        var corner = rail.PointToScreen(new System.Windows.Point(rail.ActualWidth, rail.ActualHeight));
        var anchor = PresentationSource.FromVisual(rail)!.CompositionTarget.TransformFromDevice.Transform(corner);
        double bottom = anchor.Y - 18;
        double maxHeight = Math.Max(1, rail.ActualHeight - 36);
        var dialog = new Window
        {
            Title = "桌面设置", Owner = DialogOwner, Content = host, ShowInTaskbar = false,
            Width = 352, Height = Math.Min(540, maxHeight), Left = anchor.X + 18,
            Top = bottom - Math.Min(540, maxHeight), WindowStartupLocation = WindowStartupLocation.Manual,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = _focus.IsActive,
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(12, 34, 53))
        };
        WindowTransitions.Disable(dialog);
        dialog.SourceInitialized += (_, _) => WindowTransitions.RoundCorners(dialog);
        var token = Guid.NewGuid().ToString("N");
        var page = Origin + "index.html?settings#" + token;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool files = false, pickingPhoto = false, outside = false;
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.Deactivated += (_, _) =>
        {
            if (pickingPhoto || !dialog.IsVisible) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (!dialog.IsVisible || dialog.IsActive || pickingPhoto) return;
                outside = true;
                dialog.Close();
            });
        };
        long ack = 0;
        void Reply(object message)
        {
            if (dialog.IsVisible && !view.IsDisposed)
                view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, HomeJson));
        }

        dialog.Loaded += async (_, _) =>
        {
            try
            {
                var env = await _web!.GetEnvironmentAsync().WaitAsync(TimeSpan.FromSeconds(8));
                if (!dialog.IsVisible) return;
                await view.EnsureCoreWebView2Async(env).WaitAsync(TimeSpan.FromSeconds(8));
                if (!dialog.IsVisible) return;
                var core = view.CoreWebView2;
                ConfigureLocalView(core, env);
                core.NavigationStarting += (_, e) => e.Cancel = e.Uri != page;
                core.ProcessFailed += (_, _) => Dispatcher.InvokeAsync(() =>
                {
                    if (dialog.IsVisible) dialog.Close();
                });
                core.WebMessageReceived += async (_, e) =>
                {
                    if (!dialog.IsVisible || e.Source != page || core.Source != page) return;
                    try
                    {
                        var json = e.WebMessageAsJson;
                        if (json.Length > 4096) return;
                        using var doc = JsonDocument.Parse(json);
                        var m = doc.RootElement;
                        var id = m.GetProperty("id").GetInt64();
                        if (m.GetProperty("token").GetString() != token || id <= ack) return;
                        ack = id;
                        switch (m.GetProperty("type").GetString())
                        {
                            case "ready": break;
                            case "resize":
                                dialog.Height = Math.Clamp(m.GetProperty("height").GetDouble(), Math.Min(200, maxHeight), maxHeight);
                                dialog.Top = bottom - dialog.Height;
                                return;
                            case "appearance": _appearance.Update(m.GetProperty("appearance")); break;
                            case "remove": _appearance.Remove(); break;
                            case "removeSoftware": RemoveSoftware(m.GetProperty("entryId").GetString()!); break;
                            case "import":
                                await Dispatcher.Yield();
                                if (!dialog.IsVisible) return;
                                pickingPhoto = true;
                                try { await _appearance.ImportAsync(dialog); }
                                finally { pickingPhoto = false; }
                                break;
                            case "studyFolder":
                            case "close":
                                files = m.GetProperty("type").GetString() == "studyFolder";
                                await Dispatcher.Yield();
                                if (dialog.IsVisible) dialog.Close();
                                return;
                            default: return;
                        }
                        Reply(new { type = "preferences", ack, maxHeight, appearance = _appearance.Snapshot(), settings = SettingsInfo() });
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Write(ex, "settings-message");
                        Reply(new { type = "error", message = "未能保存，请检查配置或文件权限。" });
                    }
                };
                core.Navigate(page);
                await Task.Delay(TimeSpan.FromSeconds(8));
                if (dialog.IsVisible && ack == 0) throw new TimeoutException("设置未响应。");
            }
            catch (Exception ex)
            {
                if (!dialog.IsVisible) return;
                CrashReporter.Write(ex, "settings-load");
                dialog.Close();
                SetSoftwareNotice("设置加载失败，请重试。");
            }
        };
        dialog.Show();
        await closed.Task;
        if (_closed) return;
        if (files)
        {
            ReturnToFocusDesk();
            ActivateTab("files");
        }
        else if (!outside) _softwareWindows?.RestoreSelectedWindow();
        PostHome(new { type = "softwareChanged", settings = SettingsInfo() });
        SyncHome();
    }
}
#endif
