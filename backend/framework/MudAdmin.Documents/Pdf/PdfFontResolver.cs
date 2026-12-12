using PdfSharp.Fonts;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Pdf;

/// <summary>
/// PDFsharp Core build 字体解析器：优先使用配置的字体文件，否则使用程序集内置的
/// Noto Sans SC（SIL OFL 1.1）。全局只注册一次，详见 <see cref="PdfFontRegistration"/>。
/// </summary>
internal sealed class PdfFontResolver : IFontResolver
{
    /// <summary>程序集内置字体资源名（RootNamespace + 目录 + 文件名）</summary>
    private const string EmbeddedFontResource = "MudAdmin.Documents.Pdf.Fonts.NotoSansSC-VF.ttf";

    /// <summary>
    /// 渲染侧请求的字体族名：<see cref="ResolveTypeface"/> 不按 familyName 选面（只有内置/覆盖两套文件），
    /// 因此本常量只是 MigraDoc 的占位名，不再由配置暴露（历史 <c>Pdf:FontFamily</c> 恒无效）。
    /// </summary>
    internal const string FamilyName = "Noto Sans SC";

    private const string RegularFace = "NotoSansSC#Regular";
    private const string BoldFace = "NotoSansSC#Bold";

    private readonly byte[] _regular;
    private readonly byte[] _bold;
    private readonly string _boldFace;

    public PdfFontResolver(PdfOptions options)
    {
        _regular = Load(options.FontFile);
        _bold = options.HasBoldFont ? Load(options.BoldFontFile) : _regular;
        // 没有独立粗体文件时复用同一 face，避免 PDFsharp 重复嵌入同一份字体
        _boldFace = options.HasBoldFont ? BoldFace : RegularFace;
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
