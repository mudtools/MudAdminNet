using System.Text;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// 页索引构建：分页格式（PDF/PPTX/Excel）按页码分组；无页码时按段落窗口分组，保证纯文本文档也有可定位索引。
/// <para>
/// 混排页码（部分块有页、部分块无页）不再整篇切换分支：有页块按页归组，无页块按段落窗口
/// 续接页码归入独立行，避免丢失锚点。每行摘要取该页首段正文的截断预览（确定性抽取，不调用模型）。
/// </para>
/// </summary>
public sealed class PageIndexBuilder(IIdGenerator ids)
{
    /// <summary>无页码时的段落窗口大小（每窗 = 1 个逻辑页）。</summary>
    public const int DefaultParagraphWindowSize = 5;

    /// <summary>页摘要预览的最大字符数（列宽兜底由领域层再截断）。</summary>
    public const int SummaryPreviewChars = 240;

    public IReadOnlyList<AiKnowledgePageIndex> Build(long knowledgeId, long documentId,
        IReadOnlyList<AiKnowledgeCompileChunkView> chunks, int paragraphWindowSize = DefaultParagraphWindowSize)
    {
        if (chunks.Count == 0)
        {
            return [];
        }

        var window = Math.Max(1, paragraphWindowSize);
        var rows = new List<AiKnowledgePageIndex>();
        var paged = chunks.Where(chunk => chunk.Page is not null).ToArray();
        if (paged.Length > 0)
        {
            foreach (var group in paged.GroupBy(chunk => chunk.Page!.Value)
                         .OrderBy(group => group.Key))
            {
                rows.Add(CreateRow(knowledgeId, documentId, group.Key, group.ToList()));
            }
        }

        // 无页码块：整篇无页时从 1 起窗；混排时续接最大页码，保证每个块都有可定位锚点行。
        var unpaged = chunks.Where(chunk => chunk.Page is null).ToList();
        if (unpaged.Count > 0)
        {
            var nextPageNo = paged.Length == 0 ? 1 : paged.Max(chunk => chunk.Page!.Value) + 1;
            for (var offset = 0; offset < unpaged.Count; offset += window)
            {
                var slice = unpaged.Skip(offset).Take(window).ToList();
                rows.Add(CreateRow(knowledgeId, documentId, nextPageNo++, slice));
            }
        }

        return rows;
    }

    private AiKnowledgePageIndex CreateRow(long knowledgeId, long documentId, int pageNo,
        IReadOnlyList<AiKnowledgeCompileChunkView> slice)
    {
        var title = slice.FirstOrDefault(chunk => !string.IsNullOrWhiteSpace(chunk.Heading))?.Heading ?? "";
        var summary = BuildSummary(slice);
        var row = AiKnowledgePageIndex.Create(knowledgeId, documentId, pageNo,
            slice.Select(chunk => chunk.ChunkId).ToArray(), title, summary);
        row.Id = ids.NextId();
        return row;
    }

    /// <summary>摘要预览：取该页首个非空正文，折叠空白后截断，避免把长正文整段塞进索引行。</summary>
    private static string? BuildSummary(IReadOnlyList<AiKnowledgeCompileChunkView> slice)
    {
        var content = slice.Select(chunk => chunk.Content).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var builder = new StringBuilder(content.Length);
        var lastWasSpace = false;
        foreach (var character in content)
        {
            if (char.IsWhiteSpace(character))
            {
                if (!lastWasSpace && builder.Length < SummaryPreviewChars)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }
                continue;
            }

            if (builder.Length >= SummaryPreviewChars)
            {
                break;
            }

            builder.Append(character);
            lastWasSpace = false;
        }

        var summary = builder.ToString().Trim();
        return summary.Length == 0 ? null : summary;
    }
}
