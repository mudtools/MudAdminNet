using PdfSharp.Fonts;

using RuoYi.SharedKernel.Options;

namespace RuoYi.Documents.Pdf;

/// <summary>
/// PDFsharp Core build 字体解析器：优先使用配置的字体文件，否则使用程序集内置的
/// Noto Sans SC（SIL OFL 1.1）。全局只注册一次，详见 <see cref="PdfFontRegistration"/>。
/// </summary>
internal sealed class PdfFontResolver : IFontResolver
{
    /// <summary>程序集内置字体资源名（RootNamespace + 目录 + 文件名）</summary>
    private const string EmbeddedFontResource = "RuoYi.Documents.Pdf.Fonts.NotoSansSC-VF.ttf";

    private const string RegularFace = "NotoSansSC#Regular";
    private const string BoldFace = "NotoSansSC#Bold";

    private readonly byte[] _regular;
    private readonly byte[] _bold;
    private readonly string _boldFace;

    public PdfFontResolver(PdfOptions options)
    {
        _regular = Load(options.FontFile);
        _bold = string.IsNullOrWhiteSpace(options.BoldFontFile) ? _regular : Load(options.BoldFontFile);
        // 没有独立粗体文件时复用同一 face，避免 PDFsharp 重复嵌入同一份字体
        _boldFace = ReferenceEquals(_regular, _bold) ? RegularFace : BoldFace;
    }

    public byte[]? GetFont(string faceName) => faceName == BoldFace ? _bold : _regular;

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
        => new(isBold ? _boldFace : RegularFace, false, isItalic);

    private static byte[] Load(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var path = Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(AppContext.BaseDirectory, configuredPath);
            if (!File.Exists(path))
            {
                throw new InvalidOperationException($"PDF 字体文件不存在：{path}");
            }

            return File.ReadAllBytes(path);
        }

        using var stream = typeof(PdfFontResolver).Assembly.GetManifestResourceStream(EmbeddedFontResource)
            ?? throw new InvalidOperationException($"内置 PDF 字体缺失：{EmbeddedFontResource}");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}

/// <summary>
/// PDFsharp 字体解析器的全局注册入口：字体解析器必须在使用任何字体前设置一次，
/// 因此用进程级锁 + 静态实例保证并发首次导出不会重复覆盖。
/// </summary>
internal static class PdfFontRegistration
{
    private static readonly object Gate = new();
    private static PdfFontResolver? _resolver;

    public static void EnsureInitialized(PdfOptions options)
    {
        if (Volatile.Read(ref _resolver) is not null)
        {
            return;
        }

        lock (Gate)
        {
            if (_resolver is not null)
            {
                return;
            }

            var resolver = new PdfFontResolver(options);
            GlobalFontSettings.FontResolver = resolver;
            Volatile.Write(ref _resolver, resolver);
        }
    }
}
