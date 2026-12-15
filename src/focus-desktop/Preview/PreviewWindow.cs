#if A2_PREVIEW
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using focus_desktop.Services;
using Microsoft.Web.WebView2.Core;
using WebView = Microsoft.Web.WebView2.WinForms.WebView2;
using Image = System.Windows.Controls.Image;

namespace focus_desktop;

// Visual-review build. Both bars are native, without AppBar registration or desktop ownership.
internal sealed class PreviewWindow : Window
{
    private const string Page = "https://focus-preview.invalid/index.html";
    private static readonly Dictionary<string, string> ResourcesByPath = typeof(PreviewWindow).Assembly
        .GetManifestResourceNames().Where(n => n.StartsWith("ui/", StringComparison.Ordinal))
        .ToDictionary(n => "/" + n[3..].Replace('\\', '/'));
    private readonly PreviewBars _bars;
    private readonly ColumnDefinition _rail = new() { Width = new GridLength(88) };
    private readonly WindowsFormsHost _host = new();
    private readonly TextBlock _status = new()
    {
        Text = "正在载入桌面…", Foreground = Brushes.White, FontSize = 16,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Grid _root = new();
    private WebView? _view;

    internal PreviewWindow()
    {
        Title = "Focus Desk · A2 潮汐 · 无锁预览";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = Math.Min(1280, SystemParameters.PrimaryScreenWidth - 80);
        Height = Math.Min(800, SystemParameters.PrimaryScreenHeight - 80);
        UseLayoutRounding = true;
        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 28, 45));
        _bars = new PreviewBars(Send);
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        _root.RowDefinitions.Add(new RowDefinition());
        _root.ColumnDefinitions.Add(_rail);
        _root.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumnSpan(_bars.Header, 2);
        Grid.SetRow(_bars.Sidebar, 1);
        _root.Children.Add(_bars.Header);
        _root.Children.Add(_bars.Sidebar);
        foreach (var child in new FrameworkElement[] { _status, _host })
        {
            Grid.SetRow(child, 1);
            Grid.SetColumn(child, 1);
            _root.Children.Add(child);
        }
        Content = _root;
        Loaded += async (_, _) => await LoadPreviewAsync();
        Closed += (_, _) => { _view?.Dispose(); _view = null; };
    }

    internal static new Image Icon(string key, double size)
    {
        using var stream = Resource("/assets/icons/" + key + ".png");
        return new Image { Source = Bitmap(stream), Width = size, Height = size };
    }

    private static Stream Resource(string path) =>
        typeof(PreviewWindow).Assembly.GetManifestResourceStream(ResourcesByPath[path])!;

    private static BitmapImage Bitmap(Stream source)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = source;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private async Task LoadPreviewAsync()
    {
        try
        {
            var view = new WebView
            {
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(8, 28, 45),
                BackColor = System.Drawing.Color.FromArgb(8, 28, 45)
            };
            _view = view;
            _host.Child = view;
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Paths.DataDir, "WebViewProfile"));
            if (_view != view) return;
            await view.EnsureCoreWebView2Async(env);
            if (_view != view) return;
            var core = view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.AddWebResourceRequestedFilter("https://focus-preview.invalid/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                var path = new Uri(e.Request.Uri).AbsolutePath;
                if (!ResourcesByPath.ContainsKey(path))
                {
                    e.Response = env.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "");
                    return;
                }
                var mime = Path.GetExtension(path) switch
                {
                    ".html" => "text/html; charset=utf-8", ".css" => "text/css; charset=utf-8",
                    ".js" => "text/javascript; charset=utf-8", ".png" => "image/png", ".webp" => "image/webp",
                    _ => "application/octet-stream"
                };
                e.Response = env.CreateWebResourceResponse(Resource(path), 200, "OK",
                    $"Content-Type: {mime}\r\nCache-Control: no-store\r\n" +
                    "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; base-uri 'none'; form-action 'none'");
            };
            core.WebMessageReceived += (_, e) =>
            {
                if (e.Source != Page || core.Source != Page || view != _view) return;
                try
                {
                    using var message = JsonDocument.Parse(e.WebMessageAsJson);
                    var state = message.RootElement;
                    switch (state.GetProperty("type").GetString())
                    {
                        case "bars":
                            _bars.Update(state);
                            _rail.Width = new GridLength(state.GetProperty("rail").GetBoolean() ? 88 : 0);
                            _status.Visibility = Visibility.Collapsed;
                            break;
                        case "wallpaper":
                        {
                            const string prefix = "data:image/png;base64,";
                            var data = state.GetProperty("image").GetString()!;
                            if (!data.StartsWith(prefix, StringComparison.Ordinal) || data.Length > 1048576) return;
                            using var bytes = new MemoryStream(Convert.FromBase64String(data[prefix.Length..]));
                            _root.Background = new ImageBrush(Bitmap(bytes)) { Stretch = Stretch.Fill };
                            break;
                        }
                    }
                }
                catch (Exception ex) { CrashReporter.Write(ex, "preview-message"); }
            };
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    Dispatcher.InvokeAsync(() => Failed("页面进程已退出"));
            };
            core.Navigate(Page);
            await Task.Delay(TimeSpan.FromSeconds(12));
            if (_view == view && _status.Visibility == Visibility.Visible) Failed("页面未能完成初始化");
        }
        catch (Exception ex) { if (IsVisible) Failed(ex.Message); }
    }

    private void Failed(string reason)
    {
        _host.Visibility = Visibility.Collapsed;
        _status.Text = reason + "\n请退出并重新打开预览版。";
        _status.Visibility = Visibility.Visible;
    }

    private void Send(string action, string value)
    {
        if (action == "exit") { Close(); return; }
        if (_host.Visibility != Visibility.Visible || _view?.CoreWebView2 is not { } core || core.Source != Page) return;
        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { action, value }));
        _view.Focus();
    }
}
#endif
