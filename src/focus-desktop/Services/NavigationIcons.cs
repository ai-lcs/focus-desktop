#if INTEGRATION
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace focus_desktop.Services;

// One slot per navigation entry. Rebuilding a button reuses its frozen bitmap.
internal sealed class NavigationIcons
{
    private static readonly string Folder = Path.Combine(Paths.DataDir, "navigation-icons");
    private static readonly object CacheLock = new();
    private const int MaxBytes = 256 * 1024;
    private readonly string _key;
    private BitmapSource? _source;
    private Button? _button;
    private Border? _badge;
    private CoreWebView2? _core;
    private int _revision;

    public NavigationIcons(string key, ExternalAppEntry? app = null)
    {
        _key = key;
        _ = LoadAsync(app);
    }

    internal Stream? OpenPng()
    {
        if (_source == null) return null;
        var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(_source));
        encoder.Save(stream);
        stream.Position = 0;
        return stream;
    }

    public void Attach(Button button, Border badge)
    {
        _button = button;
        _badge = badge;
        AutomationProperties.SetItemStatus(button, "badge");
        Render();
    }

    private void Render()
    {
        if (_source == null || _badge == null || _button == null) return;
        _badge.Background = Brushes.Transparent;
        _badge.Child = new System.Windows.Controls.Image { Source = _source };
        AutomationProperties.SetItemStatus(_button, "icon");
    }

    private async Task LoadAsync(ExternalAppEntry? app)
    {
        try
        {
            var source = await Task.Run(() =>
            {
                if (app == null) return Read(_key);
                var path = app.ExecutablePath ?? @"shell:AppsFolder\" + app.AppUserModelId;
                if (app.ExecutablePath != null && (path.StartsWith(@"\\") || !File.Exists(path))) return null;
                var key = app.ExecutablePath == null ? _key : _key + File.GetLastWriteTimeUtc(path).Ticks;
                if (Read(key) is { } cached) return cached;
                var icon = ExternalAppSelectionControl.ExtractIcon(path);
                if (icon != null) Write(key, icon);
                return icon;
            });
            _source ??= source;
            Render();
        }
        catch { /* Missing shell entries and unreadable caches retain the badge. */ }
    }

    public void Track(CoreWebView2 core)
    {
        if (_core == core) return;
        Detach();
        _core = core;
        try
        {
            core.FaviconChanged += OnFaviconChanged;
            OnFaviconChanged(core, EventArgs.Empty);
        }
        catch { /* Runtime without favicon support. */ }
    }

    public void Detach()
    {
        ++_revision;
        try { if (_core != null) _core.FaviconChanged -= OnFaviconChanged; }
        catch { /* The browser may already have exited. */ }
        _core = null;
    }

    private async void OnFaviconChanged(object? sender, object e)
    {
        var core = _core;
        if (core == null || core != sender) return;
        var revision = ++_revision;
        try
        {
            if (!Matches(core.Source) || string.IsNullOrEmpty(core.FaviconUri)) return;
            using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (revision != _revision || stream == null) return;
            // Copy the WebView2 COM stream on its owning thread before decoding off-thread.
            using var bytes = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (bytes.Length + count > MaxBytes) return;
                bytes.Write(buffer, 0, count);
            }
            var icon = await Task.Run(() => Decode(bytes.ToArray()));
            if (icon == null || revision != _revision || !Matches(core.Source)) return;
            _source = icon;
            Render();
            await Task.Run(() => Write(_key, icon));
        }
        catch { /* Empty favicon or a view being recovered. */ }
    }

    public bool Matches(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme is "https" or "http" && uri.GetLeftPart(UriPartial.Authority) == _key;

    private static BitmapSource? Decode(byte[] bytes)
    {
        if (bytes.Length < 24 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) is 0 or > 512
            || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) is 0 or > 512) return null;
        using var stream = new MemoryStream(bytes);
        var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        frame.Freeze();
        return frame;
    }

    private static string FileName(string key) =>
        Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".png");

    private static BitmapSource? Read(string key)
    {
        try
        {
            var file = new FileInfo(FileName(key));
            if (!file.Exists || file.Length > MaxBytes || file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30)) return null;
            return Decode(File.ReadAllBytes(file.FullName));
        }
        catch { return null; }
    }

    private static void Write(string key, BitmapSource source)
    {
        try
        {
            using var data = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            encoder.Save(data);
            if (data.Length > MaxBytes) return;
            lock (CacheLock)
            {
                var directory = Directory.CreateDirectory(Folder);
                File.WriteAllBytes(FileName(key), data.ToArray());
                foreach (var file in directory.EnumerateFiles("*.png").Where(f => f.Name.Length == 68
                    && f.Name.Take(64).All(char.IsAsciiHexDigit)).OrderByDescending(f => f.LastWriteTimeUtc).Skip(64))
                    file.Delete();
            }
        }
        catch { /* Cache writes are optional even on read-only portable storage. */ }
    }
}
#endif
