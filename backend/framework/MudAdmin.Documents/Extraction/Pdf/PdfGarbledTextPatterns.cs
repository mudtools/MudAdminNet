using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>PDF 乱码检测正则族：源生成器统一产出，供 <see cref="PdfGarbledTextDetector"/> 复用。</summary>
internal static partial class PdfGarbledTextPatterns
{
    [GeneratedRegex(@"\(cid:\d+\)", RegexOptions.Compiled)]
    public static partial Regex Cid();

    [GeneratedRegex("^[A-Z0-9]{2,6}\\+", RegexOptions.Compiled)]
    public static partial Regex SubsetFont();
}
