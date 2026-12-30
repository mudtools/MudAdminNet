using FreeSql;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Stores;

public sealed class AiKnowledgeStore(
    IFreeSql fsql,
    TimeProvider timeProvider,
    AiKnowledgeQueryScope queryScope,
    AiKnowledgeVectorOutboxWriter outboxWriter,
    IOptions<AiRagOptions> ragOptions) : IAiKnowledgeStore
{
    public async Task<AiKnowledgeBase?> GetAsync(long id, CancellationToken ct = default)
    {
        var select = await queryScope.ApplyPermissionsAsync(fsql.Select<AiKnowledgeBase>().Where(a => a.Id == id), ct);
        return await select.FirstAsync(ct);
    }

    public Task<bool> ExistsByNameAsync(string name, long? excludeId, CancellationToken ct = default)
    {
        var target = name.Trim();
        var select = fsql.Select<AiKnowledgeBase>().Where(a => a.Name == target);
        if (excludeId is { } id)
        {
            select = select.Where(a => a.Id != id);
        }
        return select.AnyAsync(ct);
    }

    public async Task AddAsync(AiKnowledgeBase entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(AiKnowledgeBase entity, bool requiresReindex, DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (!await queryScope.IsVisibleAsync(fsql, entity.Id, ct))
        {
            return false;
        }
        var currentVersion = entity.Version ?? 1;
        // 可写列的唯一清单：新增库级字段只在这里（以及实体/DTO/命令）同步一次，避免散落的逐列 Set 漏改。
        var affected = await fsql.Update<AiKnowledgeBase>()
            .Set(a => new AiKnowledgeBase
            {
                Name = entity.Name,
                Description = entity.Description,
                EmbeddingModelKey = entity.EmbeddingModelKey,
                RerankModelKey = entity.RerankModelKey,
                Status = entity.Status,
                ChunkTargetChars = entity.ChunkTargetChars,
                ChunkOverlapChars = entity.ChunkOverlapChars,
                MetadataSchemaJson = entity.MetadataSchemaJson,
                ChunkingPreset = entity.ChunkingPreset,
                ChunkOverlapPercent = entity.ChunkOverlapPercent,
                AutoQuestions = entity.AutoQuestions,
                ParentChild = entity.ParentChild,
                VectorSimilarityWeight = entity.VectorSimilarityWeight,
                VectorOnly = entity.VectorOnly,
                RankFeatureEnabled = entity.RankFeatureEnabled,
                TableRowsPerChunk = entity.TableRowsPerChunk,
                QueryExpansionEnabled = entity.QueryExpansionEnabled,
                QueryExpansionModelKey = entity.QueryExpansionModelKey,
                ClaimFilterEnabled = entity.ClaimFilterEnabled,
                DefaultOcrMode = entity.DefaultOcrMode,
                VisualModelKey = entity.VisualModelKey,
                // 编译设置端点独占写入；漏列会导致开关「返回新值但库中仍是旧值」。
                CompileEnabled = entity.CompileEnabled,
                GraphEnabled = entity.GraphEnabled,
                OntologyEnabled = entity.OntologyEnabled,
                ClaimsEnabled = entity.ClaimsEnabled,
                Version = currentVersion + 1,
                UpdateTime = nowUtc
            })
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        if (requiresReindex)
        {
            await fsql.Update<AiKnowledgeDocument>()
                .Set(a => a.Status, AiKnowledgeDocumentStatus.Pending)
                .Set(a => new AiKnowledgeDocument
                {
                    IndexGeneration = a.IndexGeneration + 1,
                    Version = (a.Version ?? 1) + 1,
                    VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                    VectorSyncError = null,
                    IndexStage = AiKnowledgeIndexProgress.StageIdle,
                    IndexProgress = 0,
                    CancelRequested = false
                })
                .Set(a => a.Attempts, 0)
                .Set(a => a.LeaseUntil, null)
                .Set(a => a.LastError, null)
                .Set(a => a.ChunkCount, 0)
                .Set(a => a.IndexedAt, null)
                .Set(a => a.UpdateTime, nowUtc)
                .Where(a => a.KnowledgeId == entity.Id)
                .ExecuteAffrowsAsync(ct);
            await outboxWriter.CreateDeleteTombstonesAsync(entity.Id, null, nowUtc,
                TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
            await outboxWriter.SupersedeOutboxesAsync(entity.Id, null, ct);
        }
        entity.Version = currentVersion + 1;
        entity.UpdateTime = nowUtc;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    /// <summary>
    /// 仅推进知识库并发版本（不改其它字段）：用于授权等"资源行未变但需串行化"的写路径，
    /// 使并发基于同一期望版本的第二次保存触发 ConcurrencyConflictException，避免静默覆盖。
    /// </summary>
    public async Task<bool> TouchVersionAsync(long id, int expectedVersion, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<AiKnowledgeBase>()
            .Set(a => a.Version, expectedVersion + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == id && a.Version == expectedVersion && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(AiKnowledgeBase entity, CancellationToken ct = default)
    {
        if (!await queryScope.IsVisibleAsync(fsql, entity.Id, ct))
        {
            return false;
        }
        var currentVersion = entity.Version ?? 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<AiKnowledgeBase>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Version = (a.Version ?? 1) + 1,
                LeaseUntil = null,
                UpdateTime = now
            })
            .Where(a => a.KnowledgeId == entity.Id)
            .ExecuteAffrowsAsync(ct);
        await outboxWriter.CreateDeleteTombstonesAsync(entity.Id, null, now,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await outboxWriter.SupersedeOutboxesAsync(entity.Id, null, ct);
        // 连同逻辑删除的历史文档一并物理清理（DisableGlobalFilter），避免删库后残留孤行。
        await fsql.Delete<AiKnowledgeChunk>().Where(a => a.KnowledgeId == entity.Id).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeDocument>().DisableGlobalFilter()
            .Where(a => a.KnowledgeId == entity.Id).ExecuteAffrowsAsync(ct);
        entity.DelFlag = "1";
        entity.Version = currentVersion + 1;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }
}
