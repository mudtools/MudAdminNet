using System.Text;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文本抽取公共结果构建：编码解码、换行归一、按上限截断；纯函数，不持有状态。
/// </summary>
internal static class DocumentResultBuilder
{
    /// <summary>无 BOM 时按 UTF-8 解码（非法字节替换为 �，避免脏数据整篇失败）</summary>
    internal static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        }
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes[3..]);
        }
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>统一换行符为 \n</summary>
    internal static string Normalize(string text) => text.Replace("\r\n", "\n");

    /// <summary>把结构化片段拼成全文并校验上限；截断时退化为单个整体片段以守住字符上限。</summary>
    internal static DocumentTextResult BuildFromSections(IReadOnlyList<DocumentSection> sections,
        DocumentExtractionLimits limits, bool mergeHyphens = false)
    {
        var normalized = sections
            .Select(section => section with { Text = Normalize(section.Text).Trim() })
            .ToList();
        if (mergeHyphens)
        {
            normalized = HyphenLineMerger.Merge(normalized);
        }

        // 空正文的区域片段（图形/表格/印章）必须存活到索引侧，否则该区域在知识库中彻底不存在；
        // 因此只判“是否完全没有文字”，不再把空片段过滤掉。
        if (normalized.All(section => string.IsNullOrWhiteSpace(section.Text)))
        {
            return DocumentTextResult.Fail("文件未包含可提取的文本");
        }

        var full = string.Join("\n", normalized.Select(section => section.Text));

        if (full.Length > limits.MaxChars)
        {
            // 字符截断后结构不再与正文对应，行快照必须置空，避免前端拿到错位框
            var truncatedText = full[..limits.MaxChars];
            return DocumentTextResult.Ok(truncatedText, [new DocumentSection(truncatedText)], truncated: true);
        }
        return DocumentTextResult.Ok(full, normalized);
    }
}
