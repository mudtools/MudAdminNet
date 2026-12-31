using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;

public sealed class AiKnowledgeRetrievalReadStore(IFreeSql fsql) : IAiKnowledgeRetrievalReadStore
{
    public async Task<IReadOnlyList<AiKnowledgeEmbeddingTarget>> ListEmbeddingTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeBase>()
            .Where(a => ids.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .OrderBy(a => a.Id)
            .ToListAsync(a => new AiKnowledgeEmbeddingTarget(a.Id, a.EmbeddingModelKey), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeCitationRow>> ListReadyCitationRowsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default)
    {
        var ids = chunkIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeBase, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, knowledge, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, knowledge, target) => chunk.KnowledgeId == knowledge.Id)
            .InnerJoin((chunk, document, knowledge, target) =>
                chunk.VectorTargetId == target.Id && target.Id == document.PublishedTargetId)
            .Where((chunk, document, knowledge, target) => ids.Contains(chunk.Id)
                && chunk.IsVisible
                && chunk.IndexGeneration == target.IndexGeneration
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && knowledge.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync((chunk, document, knowledge, target) => new AiKnowledgeCitationRow(
                chunk.Id, chunk.KnowledgeId, chunk.DocumentId, chunk.ChunkNo, chunk.Content,
                document.FileName, document.Code, knowledge.Name, chunk.TokenCount, chunk.StartPosition,
                chunk.EndPosition, chunk.Heading, chunk.Page, chunk.ParentKey, chunk.PrefixText,
                chunk.Keywords, chunk.Questions,
                // 术语加权的两个强信号位：标题与增强关键词都回表到引用行，避免送排时再查一次库。
                Title: chunk.Heading, ImportantKeyword: chunk.Keywords,
                Top: chunk.Top, Left: chunk.Left,
                // 占位块识别复用块级语义来源标记，避免召回侧另立 source 字段。
                SemanticSource: chunk.SemanticSource,
                // 多模态引用随引用行回表，供预览端渲染区域缩略图定位。
                MediaRefsJson: chunk.MediaRefsJson,
                // 块内容类别：占位过滤与降权按显式类别判定，不再从语义来源推断。
                ContentKind: chunk.ContentKind), ct);
    }

    public async Task<IReadOnlyDictionary<(long DocumentId, string ParentKey), ParentChunkContext>>
        ListParentContentsAsync(
            IReadOnlyCollection<long> documentIds, IReadOnlyCollection<string> parentKeys,
            CancellationToken ct = default)
    {
        var documents = documentIds.Distinct().ToArray();
        var keys = parentKeys.Where(key => !string.IsNullOrEmpty(key)).Distinct().ToArray();
        if (documents.Length == 0 || keys.Length == 0)
        {
            return new Dictionary<(long DocumentId, string ParentKey), ParentChunkContext>();
        }
        var rows = await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, target) =>
                chunk.VectorTargetId == target.Id && target.Id == document.PublishedTargetId)
            .Where((chunk, document, target) => documents.Contains(chunk.DocumentId)
                && keys.Contains(chunk.ParentKey!)
                && !chunk.IsVisible
                && chunk.IndexGeneration == target.IndexGeneration
                && document.Status == AiKnowledgeDocumentStatus.Ready)
            .ToListAsync((chunk, document, target) => new { chunk.Id, chunk.DocumentId, chunk.ParentKey, chunk.Content,
                chunk.TokenCount }, ct);
        var map = new Dictionary<(long DocumentId, string ParentKey), ParentChunkContext>(rows.Count);
        foreach (var row in rows)
        {
            if (!string.IsNullOrEmpty(row.ParentKey))
            {
                map[(row.DocumentId, row.ParentKey)] = new ParentChunkContext(row.Id, row.Content, row.TokenCount);
            }
        }
        return map;
    }

    public async Task<IReadOnlyDictionary<long, ReadOnlyMemory<float>>> ListChunkVectorsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default)
    {
        var ids = chunkIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, ReadOnlyMemory<float>>();
        }
        var rows = await fsql.Select<AiKnowledgeChunk>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Vector }, ct);
        var map = new Dictionary<long, ReadOnlyMemory<float>>(rows.Count);
        foreach (var row in rows)
        {
            if (row.Vector is { Length: > 0 })
            {
                map[row.Id] = new ReadOnlyMemory<float>(
                    System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(row.Vector.AsSpan()).ToArray());
            }
        }
        return map;
    }

    /// <summary>读取有元数据的文档行；无元数据的文档不返回（过滤时等价于不命中任何元数据条件）。</summary>
    public async Task<IReadOnlyList<AiKnowledgeDocumentMetaRow>> ListDocumentMetadataAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<long>? documentIds = null,
        CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        var documentFilter = documentIds?.Distinct().ToArray();
        if (documentFilter is { Length: 0 })
        {
            return [];
        }
        var query = fsql.Select<AiKnowledgeDocument>()
            .Where(a => ids.Contains(a.KnowledgeId) && a.MetaFieldsJson != null
                && a.Status == AiKnowledgeDocumentStatus.Ready);
        if (documentFilter is { Length: > 0 })
        {
            query = query.Where(a => documentFilter.Contains(a.Id));
        }
        return await query.ToListAsync(
            a => new AiKnowledgeDocumentMetaRow(a.Id, a.KnowledgeId, a.MetaFieldsJson), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeRetrievalTarget>> ListRetrievalTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeDocument, AiKnowledgeBase, AiKnowledgeVectorTarget>()
            .InnerJoin((document, knowledge, target) => document.KnowledgeId == knowledge.Id)
            .InnerJoin((document, knowledge, target) =>
                target.Id == document.PublishedTargetId && target.DocumentId == document.Id)
            .Where((document, knowledge, target) => ids.Contains(knowledge.Id)
                && knowledge.Status == AiKnowledgeStatus.Enabled
                && document.Status == AiKnowledgeDocumentStatus.Ready)
            .ToListAsync((document, knowledge, target) => new AiKnowledgeRetrievalTarget(
                knowledge.Id, document.Id, target.IndexGeneration, new AiVectorTargetSnapshot(
                    target.Id, target.KnowledgeId, target.DocumentId, target.IndexGeneration, target.Attempts,
                    target.Provider, target.CollectionName, target.Dimension, target.EmbeddingModelKey)), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeRetrievalSetting>> ListRetrievalSettingsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeBase>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new AiKnowledgeRetrievalSetting(a.Id, a.VectorSimilarityWeight, a.VectorOnly,
                a.RankFeatureEnabled, a.MetadataSchemaJson, a.ClaimFilterEnabled), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeQueryExpansionSetting>> ListQueryExpansionSettingsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeBase>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new AiKnowledgeQueryExpansionSetting(a.Id, a.QueryExpansionEnabled,
                a.QueryExpansionModelKey), ct);
    }
}
