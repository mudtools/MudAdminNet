namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// PDF 导出闸门与版面配置（配置节 <c>Pdf</c>）：
/// 行数上限独立于 Excel（PDF 全量渲染在内存中完成，5 万行会生成数百页）；
/// 字体默认使用内置的 Noto Sans SC（SIL OFL 1.1），也可通过文件路径覆盖。
/// </summary>
public sealed class PdfOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Pdf";

    /// <summary>单次 PDF 导出最大数据行数（实际取本值与 Excel:MaxExportRows 的较小者）</summary>
    public int MaxExportRows { get; set; } = 5000;

    /// <summary>是否横向 A4（宽表默认横向）</summary>
    public bool Landscape { get; set; } = true;

    /// <summary>正文字体名（MigraDoc 请求名，由字体解析器映射到实际文件）</summary>
    public string FontFamily { get; set; } = "Noto Sans SC";

    /// <summary>正文字体文件路径；为空时使用程序集内置字体</summary>
    public string? FontFile { get; set; }

    /// <summary>粗体字体文件路径；为空时复用正文字体（PDFsharp 6.2 不支持模拟加粗）</summary>
    public string? BoldFontFile { get; set; }

    /// <summary>是否配置了独立粗体字体；未配置时不要设置 Bold，避免"设置了但无效"</summary>
    public bool HasBoldFont => !string.IsNullOrWhiteSpace(BoldFontFile);

    /// <summary>正文字号（磅）</summary>
    public int FontSize { get; set; } = 9;
}
