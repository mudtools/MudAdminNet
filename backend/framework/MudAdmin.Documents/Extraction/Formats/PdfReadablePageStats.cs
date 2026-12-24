using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// 可读页统计：把“该页没有产出任何非空片段”的页列入不可读清单，供失败分类与诊断文案使用。
/// </summary>
internal static class PdfReadablePageStats
{
    /// <summary>不可读页 = 页号清单中没有任何非空正文字段的页。</summary>
    internal static List<int> Unreadable(IReadOnlyList<DocumentSection> sections,
        IReadOnlyList<int> pageNumbers)
    {
        var readablePages = sections
            .Where(section => !string.IsNullOrWhiteSpace(section.Text))
            .Select(section => section.Page ?? 0)
            .Where(page => page > 0)
            .ToHashSet();
        return [.. pageNumbers.Where(page => !readablePages.Contains(page))];
    }
}
