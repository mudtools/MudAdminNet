using System.Globalization;
using System.Runtime.InteropServices;

using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed class BuiltInVectorStore(IFreeSql fsql, IOptions<AiVectorStoreOptions> options) : IVectorStore
{
    public string Provider => AiVectorStoreOptions.BuiltIn;

    public Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default)
    {
        if (!string.Equals(options.Value.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("当前仅支持 BuiltIn 向量存储");
        }
        if (string.IsNullOrWhiteSpace(collection.Name) || collection.Dimension <= 0
            || !string.Equals(collection.Distance, "Cosine", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("内置向量集合配置无效");
        }
        AiVectorCodec.ValidateCollection(collection.Name, collection.Dimension);
        return Task.CompletedTask;
    }

    public async Task UpsertAsync(string collection, IReadOnlyList<AiVectorRecord> records,
        CancellationToken ct = default)
    {
        foreach (var record in records)
        {
            var chunkId = AiVectorCodec.GetBuiltInChunkId(record.Id);
            if (chunkId <= 0 || record.Vector.Length == 0)
            {
                throw new InvalidOperationException("内置向量记录标识或维度无效");
            }
            var vectorBytes = AiVectorCodec.Encode(record.Vector, record.Vector.Length);
            var affected = await fsql.Update<AiKnowledgeChunk>()
                .Set(a => new AiKnowledgeChunk { Vector = vectorBytes })
                .Where(a => a.Id == chunkId && a.KnowledgeId == record.KnowledgeId
                            && a.DocumentId == record.DocumentId
                            && a.IndexGeneration == record.IndexGeneration)
                .ExecuteAffrowsAsync(ct);
            if (affected == 0)
            {
                throw new InvalidOperationException("向量分段不存在或归属已变化");
            }
        }
    }

    public async Task DeleteAsync(string collection, IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        var chunkIds = ids.Select(AiVectorCodec.GetBuiltInChunkId).ToArray();
        if (chunkIds.Length > 0)
        {
            await fsql.Delete<AiKnowledgeChunk>().Where(a => chunkIds.Contains(a.Id)).ExecuteAffrowsAsync(ct);
        }
    }

    public async Task DeleteByFilterAsync(string collection, AiVectorFilter filter, CancellationToken ct = default)
    {
        if (filter.DocumentIds is not { Count: > 0 }
            || filter.DocumentGenerations is not { Count: > 0 })
        {
            throw new InvalidOperationException("内置向量兜底删除必须指定文档与精确代次");
        }
        if (filter.KnowledgeIds.Count == 0)
        {
            return;
        }
        var select = fsql.Select<AiKnowledgeChunk>().Where(a => filter.KnowledgeIds.Contains(a.KnowledgeId));
        if (filter.DocumentIds is { Count: > 0 })
        {
            select = select.Where(a => filter.DocumentIds.Contains(a.DocumentId));
        }
        var rows = await select.ToListAsync(a => new { a.Id, a.KnowledgeId, a.DocumentId, a.IndexGeneration }, ct);
        var chunkIds = rows.Where(row => filter.DocumentGenerations is not { Count: > 0 }
                || filter.DocumentGenerations.TryGetValue(row.DocumentId, out var generation)
                && generation == row.IndexGeneration)
            .Select(row => row.Id).ToList();
        if (chunkIds.Count > 0)
        {
            await fsql.Delete<AiKnowledgeChunk>().Where(a => chunkIds.Contains(a.Id)).ExecuteAffrowsAsync(ct);
        }
    }

    public async Task<IReadOnlyList<AiVectorMatch>> SearchAsync(string collection, ReadOnlyMemory<float> query,
        int topK, AiVectorFilter filter, CancellationToken ct = default)
    {
        if (query.Length == 0 || filter.KnowledgeIds.Count == 0 || filter.DocumentIds?.Count == 0)
        {
            return [];
        }
        var queryNorm = Math.Sqrt(query.Span.ToArray().Sum(value => (double)value * value));
        if (queryNorm == 0)
        {
            throw new InvalidOperationException("检索向量不能为零向量");
        }
        var select = fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, target) => chunk.VectorTargetId == target.Id
                && target.Id == document.PublishedTargetId)
            .Where((chunk, document, target) => filter.KnowledgeIds.Contains(chunk.KnowledgeId)
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && chunk.IndexGeneration == target.IndexGeneration);
        if (filter.DocumentIds is { Count: > 0 })
        {
            select = select.Where((chunk, document, target) => filter.DocumentIds.Contains(chunk.DocumentId));
        }
        var rows = await select.ToListAsync((chunk, document, target) => new
        {
            Chunk = chunk,
            TargetId = target.Id,
            document.FileName
        }, ct);
        var matches = new List<AiVectorMatch>(rows.Count);
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            if (filter.DocumentGenerations is { Count: > 0 }
                && (!filter.DocumentGenerations.TryGetValue(row.Chunk.DocumentId, out var generation)
                    || row.Chunk.IndexGeneration != generation))
            {
                continue;
            }
            var vector = row.Chunk.Vector;
            if (vector.Length != query.Length * sizeof(float))
            {
                throw new InvalidOperationException("知识分段向量维度与 Embedding 模型不一致");
            }
            var values = MemoryMarshal.Cast<byte, float>(vector);
            var dot = 0d;
            var norm = 0d;
            for (var i = 0; i < values.Length; i++)
            {
                dot += values[i] * query.Span[i];
                norm += (double)values[i] * values[i];
            }
            if (norm == 0)
            {
                continue;
            }
            matches.Add(new AiVectorMatch(
                $"{row.TargetId.ToString(CultureInfo.InvariantCulture)}:{row.Chunk.Id.ToString(CultureInfo.InvariantCulture)}",
                row.Chunk.KnowledgeId, row.Chunk.DocumentId, row.Chunk.Id, dot / (queryNorm * Math.Sqrt(norm))));
        }
        return matches.OrderByDescending(a => a.Score).ThenBy(a => a.ChunkId).Take(Math.Clamp(topK, 1, 100)).ToArray();
    }

    public async Task<bool> IsHealthyAsync(CancellationToken ct = default)
    {
        await fsql.Select<AiKnowledgeChunk>().Limit(1).CountAsync(ct);
        return true;
    }
}
