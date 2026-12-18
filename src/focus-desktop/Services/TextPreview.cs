using System.IO;
using System.Net;
using System.Text;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace focus_desktop.Services;

internal static class TextPreview
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables().UseAutoLinks().DisableHtml().Build();

    internal static string Render(string path, string studyFolder, bool fullText = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!UrlFilter.IsPathUnderDirectory(path, studyFolder))
            throw new UnauthorizedAccessException("文件不在学习目录内。");
#if INTEGRATION
        const int fullLimit = 16 * 1024 * 1024;
        int previewBytes = fullText ? fullLimit : 4 * 1024 * 1024;
        long remainingImages = 16 * 1024 * 1024;
#else
        const int fullLimit = int.MaxValue, previewBytes = int.MaxValue;
        long remainingImages = long.MaxValue;
#endif
        using var input = File.OpenRead(path);
        if (fullText && input.Length > fullLimit)
            throw new InvalidDataException("超出全文预览上限，请将文件分段后阅读。");
        var truncated = input.Length > previewBytes;
        var bytes = new byte[Math.Min(input.Length, previewBytes)];
        for (int offset = 0; offset < bytes.Length; offset += 65536)
        {
            token.ThrowIfCancellationRequested();
            input.ReadExactly(bytes.AsSpan(offset, Math.Min(65536, bytes.Length - offset)));
        }
        token.ThrowIfCancellationRequested();
        var (text, encoding) = Decode(bytes, truncated);
        token.ThrowIfCancellationRequested();
        if (text.Contains('\0')) throw new InvalidDataException("文本包含 NUL 字符；请另存为 UTF-8 或带 BOM 的 UTF-16 后重试。");
        string body;
        if (string.Equals(Path.GetExtension(path), ".md", StringComparison.OrdinalIgnoreCase))
        {
            var document = Markdown.Parse(text, Pipeline);
            var source = new Uri(new Uri(path).AbsoluteUri);
            foreach (var link in document.Descendants<LinkInline>())
            {
                token.ThrowIfCancellationRequested();
                if (!link.IsImage && link.Url?.StartsWith('#') == true) continue;
                if (!Uri.TryCreate(source, link.Url, out var uri)) { link.Url = link.IsImage ? "data:," : ""; continue; }
                if (!link.IsImage) { link.Url = uri.AbsoluteUri; continue; }
                // Images are embedded only after checking the actual local target; no remote requests.
                link.Url = "data:,";
                if (!uri.IsFile || uri.IsUnc || uri.LocalPath.StartsWith(@"\\")) continue;
                var extension = Path.GetExtension(uri.LocalPath).ToLowerInvariant();
                if (extension is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp")
                    || !UrlFilter.IsPathUnderDirectory(uri.LocalPath, studyFolder)) continue;
                try
                {
                    using var image = File.OpenRead(uri.LocalPath);
                    if (image.Length > remainingImages)
                    {
                        link.AppendChild(new LiteralInline("（图片总量超过 16 MiB，已跳过）"));
                        continue;
                    }
                    var data = new byte[image.Length];
                    image.ReadExactly(data);
                    remainingImages -= data.Length;
                    var mime = extension is ".jpg" or ".jpeg" ? "jpeg" : extension[1..];
                    link.Url = $"data:image/{mime};base64,{Convert.ToBase64String(data)}";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    link.AppendChild(new LiteralInline("（图片无法读取）"));
                }
            }
            token.ThrowIfCancellationRequested();
            body = document.ToHtml(Pipeline);
        }
        else body = $"<pre class=plain><code>{WebUtility.HtmlEncode(text)}</code></pre>";
        token.ThrowIfCancellationRequested();
        if (input.Length > fullLimit)
            body = "<aside>当前显示开头 4 MiB。全文预览上限为 16 MiB，请将文件分段后阅读。</aside>" + body;
        else if (truncated)
            body = $"<aside>当前显示开头 4 MiB。<a href=\"?full=1\">加载全文（{input.Length / 1048576d:N1} MiB）</a> 可能需要更多时间和内存。</aside>" + body;
        return Page(body, encoding);
    }

    internal static (string Text, string Encoding) Decode(byte[] bytes, bool truncated = false)
    {
        string Read(Encoding encoding, int offset = 0)
        {
            if (!truncated) return encoding.GetString(bytes, offset, bytes.Length - offset);
            // Leave a partial character at the preview boundary in the decoder.
            var chars = new char[encoding.GetMaxCharCount(bytes.Length - offset)];
            var count = encoding.GetDecoder().GetChars(bytes.AsSpan(offset), chars, flush: false);
            return new string(chars, 0, count);
        }

        // BOM detection is explicit, and every decoder rejects malformed input.
        foreach (var encoding in new Encoding[] { new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
                     new UTF8Encoding(true, true), new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true) })
        {
            var preamble = encoding.GetPreamble();
            if (bytes.AsSpan().StartsWith(preamble))
                return (Read(encoding, preamble.Length), encoding.WebName);
        }
        try { return (Read(new UTF8Encoding(false, true)), "UTF-8"); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var chinese = Encoding.GetEncoding("GB18030", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            return (Read(chinese), "GB18030（兼容 GBK）");
        }
    }

    internal static string Error(Exception error) => Page("<h1>无法读取文本</h1><p>" +
        (error is DecoderFallbackException ? "无法识别文本编码。请另存为 UTF-8 后重试。" : WebUtility.HtmlEncode(error.Message)) +
        "</p>", "请检查文件编码或访问权限");

    private static string Page(string body, string encoding) => $$"""
        <!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
        <meta name="color-scheme" content="light"><style>
        html,body{background:#fff;color:#202124;color-scheme:light}body{font:17px/1.85 'Segoe UI','Microsoft YaHei',sans-serif;margin:0;padding:clamp(16px,4vw,48px);overflow-wrap:anywhere}
        article{max-width:48em;margin:auto}article>:first-child{margin-top:0}
        pre{color:#202124;overflow:auto;tab-size:4;padding:16px;background:#f5f6f8;border-radius:8px;font:15px/1.65 Consolas,'Microsoft YaHei',monospace}
        pre.plain{white-space:pre-wrap;background:#fff;padding:0;font:inherit}pre.plain code{font:inherit}
        :not(pre)>code{font-size:.92em;color:#144f62;background:#edf5f6;border-radius:4px;padding:.12em .32em}
        h1,h2,h3{line-height:1.35;margin-top:1.3em}table{border-collapse:collapse;display:block;overflow:auto}th,td{border:1px solid #ccd1d8;padding:8px 14px}th{background:#f5f6f8}blockquote{border-left:4px solid #ccd1d8;margin-left:0;padding-left:18px}a{color:#1659a6}img{max-width:100%}code{font-family:Consolas,'Microsoft YaHei',monospace}footer{color:#68707b;font-size:12px;margin-top:32px}
        aside{background:#fff5d9;color:#704900;padding:12px 16px;border-radius:8px;margin-bottom:20px}
        </style></head><body><article>{{body}}<footer>编码：{{WebUtility.HtmlEncode(encoding)}}</footer></article></body></html>
        """;
}
