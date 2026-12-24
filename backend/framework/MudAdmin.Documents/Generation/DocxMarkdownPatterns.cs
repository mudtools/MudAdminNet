using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Generation;

/// <summary>Markdown 轻量语法正则族：源生成器统一产出，供 <see cref="OfficeDocumentDocxGenerator"/> 复用。</summary>
internal static partial class DocxMarkdownPatterns
{
    [GeneratedRegex(@"^(#{1,6})\s+(.*)$", RegexOptions.Compiled)]
    public static partial Regex Heading();

    [GeneratedRegex(@"^(\d+)\.\s+(.*)$", RegexOptions.Compiled)]
    public static partial Regex OrderedItem();

    [GeneratedRegex(@"(\*\*.+?\*\*|\*.+?\*)", RegexOptions.Compiled)]
    public static partial Regex Inline();
}
