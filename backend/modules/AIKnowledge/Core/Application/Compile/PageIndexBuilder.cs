using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// 页索引构建：分页格式（PDF/PPTX/Excel）按页码分组；无页码时按段落窗口分组，保证纯文本文档也有可定位索引。
/// </summary>
public sealed class PageIndexBuilder(IIdGenerator ids)
{
    /// <summary>无页码时的段落窗口大小（每窗 = 1 个逻辑页）。</summary>
    public const int DefaultParagraphWindowSize = 5;

    public IReadOnlyList<AiKnowledgePageIndex> Build(long knowledgeId, long documentId,
        IReadOnlyList<AiKnowledgeCompileChunkView> chunks, int paragraphWindowSize = DefaultParagraphWindowSize)
    {
        if (chunks.Count == 0)
        {
            return [];
        }

        var window = Math.Max(1, paragraphWindowSize);
        if (chunks.Any(chunk => chunk.Page is not null))
        {
            return chunks.Where(chunk => chunk.Page is not null)
                .GroupBy(chunk => chunk.Page!.Value)
                .OrderBy(group => group.Key)
                .Select(group => CreateRow(knowledgeId, documentId, group.Key, group.ToList()))
                .ToList();
        }

        var rows = new List<AiKnowledgePageIndex>();
        var pageNo = 1;
        for (var offset = 0; offset < chunks.Count; offset += window)
        {
            var slice = chunks.Skip(offset).Take(window).ToList();
            rows.Add(CreateRow(knowledgeId, documentId, pageNo++, slice));
        }
        return rows;
    }

    private AiKnowledgePageIndex CreateRow(long knowledgeId, long documentId, int pageNo,
        IReadOnlyList<AiKnowledgeCompileChunkView> slice)
    {
        var title = slice.FirstOrDefault(chunk => !string.IsNullOrWhiteSpace(chunk.Heading))?.Heading ?? "";
        var row = AiKnowledgePageIndex.Create(knowledgeId, documentId, pageNo,
            slice.Select(chunk => chunk.ChunkId).ToArray(), title);
        row.Id = ids.NextId();
        return row;
    }
}
