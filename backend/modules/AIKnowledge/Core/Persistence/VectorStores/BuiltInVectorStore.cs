using System.Globalization;
using System.Runtime.InteropServices;

using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;

public sealed partial class BuiltInVectorStore(
    IFreeSql fsql,
    IOptions<AiVectorStoreOptions> options,
    IOptions<AiRagOptions> ragOptions,
    ILogger<BuiltInVectorStore> logger) : IVectorStore
{
    /// SQL 侧游标分页的批大小（内存占用上界 = topK + BatchSize 行）</summary>
    internal const int BatchSize = 2000;

    /// <summary>上一次检索实际执行的批次数（测试断言"真的分页了"用）</summary>
    internal int LastScanBatchCount { get; private set; }

    /// <summary>上一次检索实际扫描的分段行数（含被过滤的行），用于规模告警与压测口径对齐。</summary>
    internal long LastScanChunkCount { get; private set; }

    private bool _scaleWarningRaised;

    private bool _dimensionMismatchWarningRaised;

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
        LastScanBatchCount = 0;
        LastScanChunkCount = 0;
        if (query.Length == 0 || filter.KnowledgeIds.Count == 0 || filter.DocumentIds?.Count == 0)
        {
            return [];
        }
        var queryNorm = Math.Sqrt(query.Span.ToArray().Sum(value => (double)value * value));
        if (queryNorm == 0)
        {
            throw new InvalidOperationException("检索向量不能为零向量");
        }

        // 上限统一取部署配置，禁止在适配器写死更小的常数让粗排池静默失效。
        var limit = Math.Clamp(topK, 1, options.Value.MaxSearchResults);
        var expectedLength = query.Length * sizeof(float);
        // SQL 侧按 chunk.Id 游标分页 + 只投影打分必需列，进程侧用容量 topK 的最小堆流式丢弃，
        // 内存占用从 O(全量) 降到 O(topK + BatchSize)。
        var heap = new PriorityQueue<AiVectorMatch, ScanKey>();
        long lastId = 0;
        var batches = 0;
        long scanned = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var select = fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeVectorTarget>()
                .InnerJoin((chunk, document, target) => chunk.DocumentId == document.Id)
                .InnerJoin((chunk, document, target) => chunk.VectorTargetId == target.Id
                    && target.Id == document.PublishedTargetId)
                .Where((chunk, document, target) => filter.KnowledgeIds.Contains(chunk.KnowledgeId)
                    && chunk.IsVisible
                    && document.Status == AiKnowledgeDocumentStatus.Ready
                    && chunk.IndexGeneration == target.IndexGeneration
                    && chunk.VectorDimension == target.Dimension
                    && (chunk.VectorStatus == AiKnowledgeChunkVectorStatus.Embedded
                        || chunk.VectorStatus == AiKnowledgeChunkVectorStatus.TruncatedEmbedded)
                    && chunk.Id > lastId);
            if (filter.DocumentIds is { Count: > 0 })
            {
                select = select.Where((chunk, document, target) => filter.DocumentIds.Contains(chunk.DocumentId));
            }

            // 不投影 Content / PrefixText（单行可达数十 KB），只要打分需要的列。
            var rows = await select
                .OrderBy((chunk, document, target) => chunk.Id)
                .Limit(BatchSize)
                .ToListAsync((chunk, document, target) => new
                {
                    ChunkId = chunk.Id,
                    chunk.KnowledgeId,
                    chunk.DocumentId,
                    chunk.IndexGeneration,
                    chunk.Vector,
                    TargetId = target.Id
                }, ct);
            batches++;
            scanned += rows.Count;
            if (rows.Count == 0)
            {
                break;
            }

            foreach (var row in rows)
            {
                if (filter.DocumentGenerations is { Count: > 0 }
                    && (!filter.DocumentGenerations.TryGetValue(row.DocumentId, out var generation)
                        || row.IndexGeneration != generation))
                {
                    continue;
                }
                var vector = row.Vector;
                if (vector.Length != expectedLength)
                {
                    // SQL 已按状态与维度过滤，这里兜住历史脏行：跳过而不是让单次检索整体失败。
                    if (!_dimensionMismatchWarningRaised)
                    {
                        _dimensionMismatchWarningRaised = true;
                        Log.LogBuiltInVectorDimensionSkipped(logger, row.ChunkId, vector.Length, expectedLength);
                    }

                    continue;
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

                var match = new AiVectorMatch(
                    $"{row.TargetId.ToString(CultureInfo.InvariantCulture)}:{row.ChunkId.ToString(CultureInfo.InvariantCulture)}",
                    row.KnowledgeId, row.DocumentId, row.ChunkId, dot / (queryNorm * Math.Sqrt(norm)));
                var key = new ScanKey(match.Score, row.ChunkId);
                if (heap.Count < limit)
                {
                    heap.Enqueue(match, key);
                }
                else if (heap.TryPeek(out _, out var worst) && key.CompareTo(worst) > 0)
                {
                    heap.Dequeue();
                    heap.Enqueue(match, key);
                }
            }

            lastId = rows[^1].ChunkId;
            if (rows.Count < BatchSize)
            {
                break;
            }
        }

        LastScanBatchCount = batches;
        LastScanChunkCount = scanned;

        // 全表扫描的规模告警：每实例只提醒一次，避免大库每次检索都刷日志；
        // ops/status 另有 VisibleChunks/迁移建议作为常驻诊断，不依赖日志。
        var warningThreshold = ragOptions.Value.BuiltInVectorScaleWarningChunks;
        if (warningThreshold > 0 && scanned > warningThreshold && !_scaleWarningRaised)
        {
            _scaleWarningRaised = true;
            Log.LogBuiltInVectorScaleWarning(logger, scanned, warningThreshold);
        }

        return heap.UnorderedItems
            .Select(item => item.Element)
            .OrderByDescending(a => a.Score)
            .ThenBy(a => a.ChunkId)
            .ToArray();
    }

    public async Task<bool> IsHealthyAsync(CancellationToken ct = default)
    {
        await fsql.Select<AiKnowledgeChunk>().Limit(1).CountAsync(ct);
        return true;
    }

    /// <summary>堆序：分数小者先出堆；分数相同时 ChunkId 大者先出堆——最终留下的即"分数降序、ChunkId 升序"的前 N。</summary>
    private readonly record struct ScanKey(double Score, long ChunkId) : IComparable<ScanKey>
    {
        public int CompareTo(ScanKey other)
        {
            var byScore = Score.CompareTo(other.Score);
            return byScore != 0 ? byScore : other.ChunkId.CompareTo(ChunkId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "内置向量库单次检索扫描了 {ScannedChunks} 个分段，超过告警阈值 {WarningChunks}；" +
                      "建议迁移到 PgVector 或 Qdrant 以获得近似索引")]
        public static partial void LogBuiltInVectorScaleWarning(ILogger logger, long scannedChunks,
            int warningChunks);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "内置向量库跳过了维度不一致的分段：chunkId={ChunkId}，实际字节 {ActualBytes}，期望字节 {ExpectedBytes}")]
        public static partial void LogBuiltInVectorDimensionSkipped(ILogger logger, long chunkId, int actualBytes,
            int expectedBytes);
    }
}
