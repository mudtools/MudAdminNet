using System.Globalization;
using System.Text.Json;

using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Indexing;

/// <summary>
/// 向量侧跨存储维护：删除墓碑、outbox 取代、向量记录读取与索引租约释放。
/// 由知识库/文档/发布/outbox 各存储共同注入，避免存储之间相互依赖或继承基类。
/// </summary>
public sealed partial class AiKnowledgeVectorOutboxWriter(IFreeSql fsql)
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    /// <summary>为目标代次下所有外部向量目标补建删除墓碑（内置向量随库表清理，无需墓碑）。</summary>
    public async Task CreateDeleteTombstonesAsync(long knowledgeId, long? documentId, DateTime nowUtc,
        TimeSpan retention, CancellationToken ct)
    {
        var query = fsql.Select<AiKnowledgeVectorTarget>().Where(a => a.KnowledgeId == knowledgeId);
        if (documentId is > 0)
        {
            query = query.Where(a => a.DocumentId == documentId.Value);
        }
        foreach (var row in await query.ToListAsync(ct))
        {
            var target = ToSnapshot(row);
            if (IsBuiltIn(target.Provider))
            {
                continue;
            }
            await CreateDeleteTombstoneAsync(target, await LoadVectorIdsAsync(target, ct), nowUtc, retention, ct);
        }
    }

    /// <summary>为重跑文档补建未发布目标的墓碑；已发布目标仍受引用约束，不清理。</summary>
    public async Task CreateUnpublishedDeleteTombstonesAsync(long documentId, long? publishedTargetId,
        DateTime nowUtc, TimeSpan retention, CancellationToken ct)
    {
        var query = fsql.Select<AiKnowledgeVectorTarget>().Where(a => a.DocumentId == documentId);
        if (publishedTargetId is > 0)
        {
            query = query.Where(a => a.Id != publishedTargetId);
        }
        foreach (var row in await query.ToListAsync(ct))
        {
            var target = ToSnapshot(row);
            if (!IsBuiltIn(target.Provider))
            {
                await CreateDeleteTombstoneAsync(target, await LoadVectorIdsAsync(target, ct), nowUtc, retention, ct);
            }
        }
    }

    /// <summary>写入或复用一条删除墓碑；存在活跃 upsert 租约时顺延到租约到期后再清理。</summary>
    public async Task CreateDeleteTombstoneAsync(AiVectorTargetSnapshot target, IReadOnlyList<string> ids,
        DateTime nowUtc, TimeSpan retention, CancellationToken ct)
    {
        if (IsBuiltIn(target.Provider))
        {
            return;
        }
        var activeLease = await fsql.Select<AiKnowledgeVectorOutbox>()
            .Where(a => a.TargetId == target.TargetId
                        && a.Status == AiKnowledgeVectorOutboxStatus.Upserting && a.LeaseUntil > nowUtc)
            .ToListAsync(a => a.LeaseUntil, ct);
        await fsql.InsertOrUpdate<AiKnowledgeVectorDelete>()
            .SetSource(new AiKnowledgeVectorDelete
            {
                Id = target.TargetId,
                DedupeKey = $"{target.DocumentId}:{target.Generation}:{target.Attempts}:{target.Provider}",
                KnowledgeId = target.KnowledgeId,
                DocumentId = target.DocumentId,
                IndexGeneration = target.Generation,
                Attempts = target.Attempts,
                Provider = target.Provider,
                CollectionName = target.Collection,
                Dimension = target.Dimension,
                EmbeddingModelKey = target.EmbeddingModelKey,
                VectorIdsJson = JsonSerializer.Serialize(ids, JsonOptions),
                RetainUntil = nowUtc.Add(retention),
                NextAttemptAt = activeLease.Count > 0 ? activeLease.Max() : null
            }).IfExistsDoNothing().ExecuteAffrowsAsync(ct);
    }

    /// <summary>把尚未终结的 outbox 任务标记为被新代次取代，避免旧任务继续发布。</summary>
    public async Task SupersedeOutboxesAsync(long knowledgeId, long? documentId, CancellationToken ct)
    {
        var query = fsql.Select<AiKnowledgeVectorOutbox>().Where(a => a.KnowledgeId == knowledgeId);
        if (documentId is > 0)
        {
            query = query.Where(a => a.DocumentId == documentId.Value);
        }
        var rows = await query.Where(a => a.Status != AiKnowledgeVectorOutboxStatus.Succeeded
            && a.Status != AiKnowledgeVectorOutboxStatus.Superseded).ToListAsync(ct);
        foreach (var row in rows)
        {
            await fsql.Update<AiKnowledgeVectorOutbox>()
                .Set(a => new AiKnowledgeVectorOutbox
                {
                    Status = AiKnowledgeVectorOutboxStatus.Superseded,
                    OwnerId = null,
                    LeaseUntil = null,
                    NextAttemptAt = null,
                    Version = a.Version + 1
                }).Where(a => a.Id == row.Id).ExecuteAffrowsAsync(ct);
        }
    }

    /// <summary>
    /// 读取目标代次的可见分段向量记录（供 outbox 携带上传）。
    /// 只上传有效向量块：状态必须为 embedded/truncated_embedded 且声明维度与目标一致；
    /// 缺向量块仍留在库表参与关键词通道，但不进外部向量集合。
    /// </summary>
    public async Task<IReadOnlyList<AiVectorRecord>> LoadVectorRecordsAsync(AiVectorTargetSnapshot target,
        CancellationToken ct)
    {
        var rows = await fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.VectorTargetId == target.TargetId && a.IndexGeneration == target.Generation
                        && a.IsVisible
                        && (a.VectorStatus == AiKnowledgeChunkVectorStatus.Embedded
                            || a.VectorStatus == AiKnowledgeChunkVectorStatus.TruncatedEmbedded)
                        && a.VectorDimension == target.Dimension)
            .OrderBy(a => a.ChunkNo)
            .ToListAsync(a => new { a.Id, a.KnowledgeId, a.DocumentId, a.IndexGeneration, a.Vector }, ct);
        var records = new List<AiVectorRecord>(rows.Count);
        foreach (var row in rows)
        {
            // SQL 已按状态与维度过滤；解码同时校验字节长度与有限值，杜绝把坏字节推给外部存储。
            var vector = AiVectorCodec.Decode(row.Vector, target.Dimension);
            records.Add(new AiVectorRecord(
                $"{target.TargetId.ToString(CultureInfo.InvariantCulture)}:{row.Id.ToString(CultureInfo.InvariantCulture)}",
                row.KnowledgeId, row.DocumentId, row.Id, row.IndexGeneration, vector));
        }

        return records;
    }

    /// <summary>读取目标代次的向量主键列表（供墓碑复用，删除时按主键精确清理）；只投影 Id，与向量有效性解耦。</summary>
    public async Task<IReadOnlyList<string>> LoadVectorIdsAsync(AiVectorTargetSnapshot target,
        CancellationToken ct)
    {
        var chunkIds = await fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.VectorTargetId == target.TargetId && a.IndexGeneration == target.Generation && a.IsVisible)
            .ToListAsync(a => a.Id, ct);
        return chunkIds
            .Select(id => $"{target.TargetId.ToString(CultureInfo.InvariantCulture)}:{id.ToString(CultureInfo.InvariantCulture)}")
            .ToArray();
    }

    /// <summary>
    /// 索引租约释放收口：置 Cancelled、清空租约并递增版本；仅当前代次且仍持有租约时生效。
    /// 发布路径与索引器收口共用，保证取消语义一致。
    /// </summary>
    public async Task<bool> CancelIndexCoreAsync(AiKnowledgeIndexLease lease, DateTime nowUtc,
        CancellationToken ct)
    {
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Cancelled)
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                VectorSyncError = null,
                IndexStage = AiKnowledgeIndexProgress.StageIdle,
                IndexProgress = 0,
                CancelRequested = false,
                LastError = null
            })
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .SetRaw("version = version + 1")
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == lease.DocumentId
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == lease.Generation
                        && a.LeaseUntil == lease.LeaseUntil
                        && a.LastRunId == lease.RunId)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public static AiVectorTargetSnapshot ToSnapshot(AiKnowledgeVectorTarget target)
        => new(target.Id, target.KnowledgeId, target.DocumentId, target.IndexGeneration, target.Attempts,
            target.Provider, target.CollectionName, target.Dimension, target.EmbeddingModelKey);

    public static bool IsBuiltIn(string provider)
        => string.Equals(provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase);

    /// <summary>秒级精度足以表达租约，并避免 SQLite 文本时间比较受亚秒精度影响。</summary>
    public static DateTime TruncateSeconds(DateTime value)
        => new(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, value.Kind);
}
