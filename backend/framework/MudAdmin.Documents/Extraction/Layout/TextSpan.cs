using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 页内文本片段（显示坐标：pt，左上原点，y 向下）。
/// <para>
/// <b>单一形态</b>（docs/需求说明-06-AI知识库.md §3/R4）：文字层页的 PDF 单词与 OCR 页的识别行都收敛到本类型，
/// 于是区域归属、表格填充、阅读顺序、section 首坐标只有一套实现。
/// 旧链路里“PDF 单词 + OCR 字符框”两种形态各自演化，正是表格填充无法复用的根因。
/// </para>
/// </summary>
internal sealed record TextSpan(string Text, double Left, double Top, double Right, double Bottom,
    double? Score = null)
{
    public double CenterX => (Left + Right) / 2;

    public double CenterY => (Top + Bottom) / 2;

    public double Width => Right - Left;

    public double Height => Bottom - Top;

    public double Area => Math.Max(0, Width) * Math.Max(0, Height);

    /// <summary>OCR 行框 → 片段（归一化坐标 × 页面尺寸），并带上识别置信度。</summary>
    public static TextSpan FromOcrLine(OcrTextLine line, double pageWidth, double pageHeight)
        => new(line.Text, line.Left * pageWidth, line.Top * pageHeight,
            line.Right * pageWidth, line.Bottom * pageHeight, line.Score);
}

/// <summary>行级文本（同 <see cref="TextSpan"/> 坐标系），由 <see cref="PdfTextLines.GroupLines"/> 产出。</summary>
internal sealed record TextLine(string Text, double Left, double Top, double Right, double Bottom)
{
    public double CenterX => (Left + Right) / 2;

    public double CenterY => (Top + Bottom) / 2;

    public double Area => Math.Max(0, Right - Left) * Math.Max(0, Bottom - Top);
}
