using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;

namespace focus_desktop.Services;

internal sealed class HomeAppearance
{
    private const int MaxBytes = 24 * 1024 * 1024;
    private static readonly string SettingsPath = Path.Combine(Paths.DataDir, "appearance.json");
    private static readonly string Photos = Path.Combine(Paths.DataDir, "wallpaper");
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed record Settings(int Frost = 26, int Shade = 48, bool ShowTask = true,
        bool ShowQuote = true, string Scene = "tide", string Photo = "")
    {
        public bool IsValid() => Frost is >= 6 and <= 48 && Shade is >= 28 and <= 82
            && Scene is "tide" or "stars" or "dunes" or "choose";

        public Settings WithoutPhoto() => this with { Photo = "", Scene = Scene == "choose" ? "tide" : Scene };
    }

    private Settings _settings = Load();
    private int _selection;
    private string PhotoUrl => _settings.Photo == "" ? "" : "https://focus-home.invalid/wallpaper/" + _settings.Photo;

    public string PhotoMimeType => "image/" + Path.GetExtension(_settings.Photo).TrimStart('.');

    public object Snapshot() => new { _settings.Frost, _settings.Shade, _settings.ShowTask,
        _settings.ShowQuote, _settings.Scene, photoUrl = PhotoUrl };

    private static Settings Load()
    {
        try
        {
            if (new FileInfo(SettingsPath) is not { Exists: true, Length: <= 4096 }) return new();
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath), Json);
            if (settings == null || !settings.IsValid()) return new();
            string name = settings.Photo;
            if (name == null || name.Length < 33 || !Guid.TryParseExact(name[..32], "N", out _)
                || name[32..] is not (".jpeg" or ".png" or ".webp" or ".avif")
                || new FileInfo(Path.Combine(Photos, name)) is not { Exists: true, Length: > 0 and <= MaxBytes })
                return settings.WithoutPhoto();
            return settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    private void Save(Settings next)
    {
        Directory.CreateDirectory(Paths.DataDir);
        AtomicFile.WriteAllText(SettingsPath, JsonSerializer.Serialize(next, Json));
        _settings = next;
    }

    public void Update(JsonElement appearance)
    {
        var next = new Settings(appearance.GetProperty("frost").GetInt32(), appearance.GetProperty("shade").GetInt32(),
            appearance.GetProperty("showTask").GetBoolean(), appearance.GetProperty("showQuote").GetBoolean(),
            appearance.GetProperty("scene").GetString() ?? "", _settings.Photo);
        if (!next.IsValid() || (next.Scene == "choose" && next.Photo == ""))
            throw new InvalidDataException("外观设置无效。");
        _selection++;
        Save(next);
    }

    public async Task ImportAsync(Window owner)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择壁纸",
            Filter = "图片|*.jpg;*.jpeg;*.png;*.webp;*.avif"
        };
        if (dialog.ShowDialog(owner) == true) await ImportFileAsync(dialog.FileName);
    }

    internal async Task ImportFileAsync(string path)
    {
        int selection = ++_selection;
        string name = await Task.Run(() => CopyPhoto(path));
        string old = _settings.Photo;
        try
        {
            if (selection != _selection) return;
            Save(_settings with { Scene = "choose", Photo = name });
        }
        finally
        {
            if (name != _settings.Photo) File.Delete(Path.Combine(Photos, name));
        }
        if (old != "") File.Delete(Path.Combine(Photos, old));
    }

    private static string CopyPhoto(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length is <= 0 or > MaxBytes) throw new InvalidDataException("照片大小须在 24 MiB 以内。");
        Span<byte> header = stackalloc byte[16];
        input.ReadExactly(header);
        string extension = header.StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ? ".jpeg"
            : header.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? ".png"
            : header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8) ? ".webp"
            : header[4..12].SequenceEqual("ftypavif"u8) ? ".avif"
            : throw new InvalidDataException("请选择 JPG、PNG、WebP 或 AVIF 图片。");
        input.Position = 0;
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        if (decoder.Frames.Count != 1 || frame.PixelWidth > 8192 || frame.PixelHeight > 8192
            || (long)frame.PixelWidth * frame.PixelHeight > 32_000_000)
            throw new InvalidDataException("请选择 3200 万像素以内、单边不超过 8192 像素的静态图片。");

        // 分段解码，检查完整图像，避免额外分配一整幅位图。
        int stride = (frame.PixelWidth * frame.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * 64];
        for (int y = 0; y < frame.PixelHeight; y += 64)
            frame.CopyPixels(new Int32Rect(0, y, frame.PixelWidth, Math.Min(64, frame.PixelHeight - y)), pixels, stride, 0);

        Directory.CreateDirectory(Photos);
        string name = Guid.NewGuid().ToString("N") + extension;
        string target = Path.Combine(Photos, name);
        try
        {
            input.Position = 0;
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
            input.CopyTo(output);
            return name;
        }
        catch
        {
            File.Delete(target);
            throw;
        }
    }

    internal async Task ImportLegacyAsync(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || File.Exists(SettingsPath)
            || fileName != Path.GetFileName(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
        try
        {
            var assets = new DirectoryInfo(Path.Combine(Paths.DataDir, "assets"));
            var photo = new FileInfo(Path.Combine(assets.FullName, fileName));
            if (!photo.Exists || assets.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || photo.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            await ImportFileAsync(photo.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or NotSupportedException or FormatException or ArgumentException)
        {
            CrashReporter.Write(ex, "legacy-wallpaper");
        }
    }

    public void Remove()
    {
        _selection++;
        string old = _settings.Photo;
        if (old == "") return;
        Save(_settings.WithoutPhoto());
        File.Delete(Path.Combine(Photos, old));
    }

    public void PhotoFailed(string photoUrl)
    {
        if (photoUrl != "" && photoUrl == PhotoUrl) Remove();
    }

    public Stream? OpenPhoto(string absoluteUri)
    {
        if (_settings.Photo == "" || absoluteUri != PhotoUrl) return null;
        try
        {
            var file = new FileInfo(Path.Combine(Photos, _settings.Photo));
            if (!file.Exists || file.Length is <= 0 or > MaxBytes || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return null;
            return file.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
