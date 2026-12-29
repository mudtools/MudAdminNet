using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// 编译产物持久化：四张只读派生表的读写、状态机 CAS、健康视图与文档级联清理。
/// 产物为物理替换（重编时先删后插），不做版本化双轨读取。
/// </summary>
public sealed partial class AiKnowledgeCompileStore(
    IFreeSql fsql,
    TimeProvider timeProvider,
    ILogger<AiKnowledgeCompileStore> logger) : IAiKnowledgeCompileStore
{
    public async Task<IReadOnlyList<AiKnowledgeCompileChunkView>> LoadChunksAsync(long documentId,
        CancellationToken ct = default)
    {
        if (documentId <= 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == documentId && a.IsVisible)
            .OrderBy(a => a.ChunkNo)
            .ToListAsync(a => new AiKnowledgeCompileChunkView(a.Id, a.ChunkNo, a.Content, a.Heading,
                a.HeadingLevel, a.Page, a.StartPosition, a.EndPosition, a.IsVisible), ct);
    }

    public async Task<IReadOnlyList<long>> ListReadyDocumentIdsAsync(long knowledgeId,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.KnowledgeId == knowledgeId && a.Status == AiKnowledgeDocumentStatus.Ready)
            .OrderBy(a => a.Id)
            .ToListAsync(a => a.Id, ct);
    }

    public async Task<AiKnowledgeCompileState?> LoadStateAsync(long knowledgeId, long documentId,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0 || documentId <= 0)
        {
            return null;
        }
        return await fsql.Select<AiKnowledgeCompileState>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId)
            .FirstAsync(ct);
    }

    public async Task<AiKnowledgeCompileBeginOutcome> TryBeginAsync(long knowledgeId, long documentId,
        string? digest, bool force, DateTime startedAtUtc, CancellationToken ct = default)
    {
        var existing = await LoadStateAsync(knowledgeId, documentId, ct);
        if (existing is null)
        {
            var created = AiKnowledgeCompileState.Create(knowledgeId, documentId);
            created.MarkCompiling(digest, startedAtUtc);
            try
            {
                await fsql.Insert(created).ExecuteAffrowsAsync(ct);
                return new AiKnowledgeCompileBeginOutcome(true, created.Status);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 并发首编撞唯一索引：转为对已存在行的 CAS 判定，不把争用误报成编译失败。
                Log.LogConcurrentCreateFailed(logger, ex, knowledgeId, documentId);
                existing = await LoadStateAsync(knowledgeId, documentId, ct);
                if (existing is null)
                {
                    throw;
                }
            }
        }

        if (!force && existing.Status == AiKnowledgeCompileStatus.Compiling)
        {
            return new AiKnowledgeCompileBeginOutcome(false, existing.Status);
        }

        existing.MarkCompiling(digest, startedAtUtc);
        var affected = await BuildUpdate(existing, startedAtUtc)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            var latest = await LoadStateAsync(knowledgeId, documentId, ct);
            return new AiKnowledgeCompileBeginOutcome(false, latest?.Status ?? AiKnowledgeCompileStatus.Pending);
        }
        return new AiKnowledgeCompileBeginOutcome(true, existing.Status);
    }

    public async Task CompleteAsync(long knowledgeId, long documentId, string? digest,
        AiKnowledgeCompileArtifactCounts counts, IReadOnlyList<AiKnowledgeStructureNode> nodes,
        IReadOnlyList<AiKnowledgePageIndex> pages, IReadOnlyList<AiKnowledgeWiki> wiki,
        AiKnowledgeGraphArtifacts? graph, DateTime finishedAtUtc,
        IReadOnlyList<AiKnowledgeClaim>? claims = null, CancellationToken ct = default)
    {
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is null)
        {
            // 文档已被删除或状态被清理：产物不再落库，避免孤儿行。
            return;
        }
        // 幂等：同 digest 已完成（重复投递/并发重编）时不重复写产物。
        if (state.Status == AiKnowledgeCompileStatus.Ready
            && string.Equals(state.Digest, digest, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        await DeleteArtifactsAsync(documentId, ct);
        await InsertArtifactsAsync(nodes, pages, wiki, graph, knowledgeId, documentId, ct);
        if (claims is { Count: > 0 })
        {
            await InsertBatchAsync(claims, 200, ct);
        }
        state.MarkReady(counts, finishedAtUtc);
        var affected = await BuildUpdate(state, finishedAtUtc).ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            Log.LogCompleteSuperseded(logger, knowledgeId, documentId);
        }
    }

    public async Task FailAsync(long knowledgeId, long documentId, string errorCode, string? message,
        DateTime finishedAtUtc, CancellationToken ct = default)
    {
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is null || state.Status is AiKnowledgeCompileStatus.Ready
            or AiKnowledgeCompileStatus.Skipped)
        {
            // 终态由后续重编或更高优先写者收口；失败结果不得覆盖它。
            return;
        }
        state.MarkFailed(errorCode, message, finishedAtUtc);
        var affected = await BuildUpdate(state, finishedAtUtc).ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            Log.LogFailSuperseded(logger, knowledgeId, documentId);
        }
    }

    /// <summary>记录当前编译阶段；状态行缺失、终态或已被更高优先写者抢占时静默忽略。</summary>
    public async Task UpdateStageAsync(long knowledgeId, long documentId, string stage,
        CancellationToken ct = default)
    {
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is null || state.Status is AiKnowledgeCompileStatus.Ready
            or AiKnowledgeCompileStatus.Skipped)
        {
            return;
        }
        state.Stage = stage;
        var affected = await BuildUpdate(state, timeProvider.GetUtcNow().UtcDateTime).ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            Log.LogStageSuperseded(logger, knowledgeId, documentId, stage);
        }
    }

    public async Task SkipAsync(long knowledgeId, long documentId, string errorCode, string? reason,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is null)
        {
            var created = AiKnowledgeCompileState.Create(knowledgeId, documentId);
            created.MarkSkipped(errorCode, reason);
            await fsql.Insert(created).ExecuteAffrowsAsync(ct);
            return;
        }
        state.MarkSkipped(errorCode, reason);
        var affected = await BuildUpdate(state, now).ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            Log.LogSkipSuperseded(logger, knowledgeId, documentId);
        }
    }

    public async Task<AiKnowledgeCompileHealthVo> LoadHealthAsync(long knowledgeId, long? documentId,
        bool compileEnabled, CancellationToken ct = default)
    {
        var query = fsql.Select<AiKnowledgeDocument, AiKnowledgeCompileState>()
            .LeftJoin((document, state) => document.Id == state.DocumentId
                                            && document.KnowledgeId == state.KnowledgeId)
            .Where((document, state) => document.KnowledgeId == knowledgeId
                                        && document.Status == AiKnowledgeDocumentStatus.Ready);
        if (documentId is not null)
        {
            query = query.Where((document, state) => document.Id == documentId);
        }

        var rows = await query
            .OrderBy((document, state) => document.Id)
            .ToListAsync((document, state) => new { Document = document, State = state }, ct);

        var details = rows.Select(row =>
        {
            var state = row.State;
            var status = state?.Status ?? AiKnowledgeCompileStatus.Pending;
            return new AiKnowledgeCompileStateVo(
                row.Document.Id,
                row.Document.FileName,
                status,
                state?.Digest,
                state?.Stage,
                state?.ErrorCode,
                state?.ErrorMessage,
                state?.GetArtifactCounts() ?? new AiKnowledgeCompileArtifactCounts(0, 0, 0),
                state?.StartedAtUtc,
                state?.FinishedAtUtc);
        }).ToList();

        return new AiKnowledgeCompileHealthVo(
            knowledgeId,
            compileEnabled,
            details.Count,
            details.Count(item => item.Status == AiKnowledgeCompileStatus.Ready),
            details.Count(item => item.Status == AiKnowledgeCompileStatus.Failed),
            details.Count(item => item.Status is AiKnowledgeCompileStatus.Pending
                or AiKnowledgeCompileStatus.Compiling),
            details.Count(item => item.Status == AiKnowledgeCompileStatus.Skipped),
            details);
    }

    public async Task<IReadOnlyList<AiKnowledgeStructureNode>> LoadTreeAsync(long knowledgeId, long documentId,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0 || documentId <= 0)
        {
            return [];
        }
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is not { Status: AiKnowledgeCompileStatus.Ready })
        {
            return [];
        }
        // FreeSql 的 ISelect 不暴露稳定的多列 ThenBy 链式 API，此处取数后在内存内排序（单文档节点规模可控）。
        var nodes = await fsql.Select<AiKnowledgeStructureNode>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId)
            .ToListAsync(ct);
        return [.. nodes.OrderBy(a => a.Level).ThenBy(a => a.OrderNo)];
    }

    public async Task<IReadOnlyList<AiKnowledgePageIndex>> LoadPagesAsync(long knowledgeId, long documentId,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0 || documentId <= 0)
        {
            return [];
        }
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is not { Status: AiKnowledgeCompileStatus.Ready })
        {
            return [];
        }
        return await fsql.Select<AiKnowledgePageIndex>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId)
            .OrderBy(a => a.PageNo)
            .ToListAsync(ct);
    }

    public async Task PurgeAsync(long knowledgeId, long documentId, CancellationToken ct = default)
    {
        await fsql.Delete<AiKnowledgeStructureNode>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgePageIndex>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeWiki>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeEntity>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeRelation>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeOntologyAssertion>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeClaim>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeCompileState>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
    }

    /// <summary>状态行乐观锁更新：以加载时版本为期望，任何字段都按内存值回写。</summary>
    private IUpdate<AiKnowledgeCompileState> BuildUpdate(AiKnowledgeCompileState state, DateTime now)
        => fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Stage, state.Stage)
            .Set(a => a.Digest, state.Digest)
            .Set(a => a.Status, state.Status)
            .Set(a => a.ErrorCode, state.ErrorCode)
            .Set(a => a.ErrorMessage, state.ErrorMessage)
            .Set(a => a.ArtifactCountsJson, state.ArtifactCountsJson)
            .Set(a => a.StartedAtUtc, state.StartedAtUtc)
            .Set(a => a.FinishedAtUtc, state.FinishedAtUtc)
            .Set(a => new AiKnowledgeCompileState { Version = a.Version + 1 })
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == state.Id && a.Version == state.Version && a.DelFlag == "0");

    private async Task DeleteArtifactsAsync(long documentId, CancellationToken ct)
    {
        await fsql.Delete<AiKnowledgeStructureNode>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgePageIndex>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeWiki>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeEntity>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeRelation>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeOntologyAssertion>().Where(a => a.DocumentId == documentId)
            .ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeClaim>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
    }

    private async Task InsertArtifactsAsync(IReadOnlyList<AiKnowledgeStructureNode> nodes,
        IReadOnlyList<AiKnowledgePageIndex> pages, IReadOnlyList<AiKnowledgeWiki> wiki,
        AiKnowledgeGraphArtifacts? graph, long knowledgeId, long documentId, CancellationToken ct)
    {
        const int insertBatchSize = 200;
        await InsertBatchAsync(nodes, insertBatchSize, ct);
        await InsertBatchAsync(pages, insertBatchSize, ct);
        await InsertBatchAsync(wiki, insertBatchSize, ct);
        if (graph is null)
        {
            return;
        }

        if (graph.Entities.Count > 0)
        {
            await InsertBatchAsync(graph.Entities, insertBatchSize, ct);
        }
        var relations = await ResolveRelationsAsync(graph, knowledgeId, documentId, ct);
        if (relations.Count > 0)
        {
            await InsertBatchAsync(relations, insertBatchSize, ct);
        }
        if (graph.Assertions.Count > 0)
        {
            await InsertBatchAsync(graph.Assertions, insertBatchSize, ct);
        }
    }

    /// <summary>
    /// 关系端点解析：实体落库后按 <c>(normalized_name, type)</c> 回查主键，未绑定与自环丢弃。
    /// 不依赖具体提供商的标识回填行为，跨数据库语义一致。
    /// </summary>
    private async Task<IReadOnlyList<AiKnowledgeRelation>> ResolveRelationsAsync(AiKnowledgeGraphArtifacts graph,
        long knowledgeId, long documentId, CancellationToken ct)
    {
        if (graph.Relations.Count == 0 || graph.Entities.Count == 0)
        {
            return [];
        }

        var inserted = await fsql.Select<AiKnowledgeEntity>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId)
            .ToListAsync(a => new { a.Id, a.NormalizedName, a.Type }, ct);
        var idByKey = inserted
            .GroupBy(row => (row.NormalizedName, row.Type))
            .ToDictionary(group => group.Key, group => group.First().Id);

        var relations = new List<AiKnowledgeRelation>(graph.Relations.Count);
        foreach (var raw in graph.Relations)
        {
            var sourceKey = (AiKnowledgeGraphNormalizer.NormalizeName(raw.SourceName),
                AiKnowledgeGraphNormalizer.NormalizeType(raw.SourceType));
            var targetKey = (AiKnowledgeGraphNormalizer.NormalizeName(raw.TargetName),
                AiKnowledgeGraphNormalizer.NormalizeType(raw.TargetType));
            if (!idByKey.TryGetValue(sourceKey, out var sourceId) || !idByKey.TryGetValue(targetKey, out var targetId)
                || sourceId == targetId)
            {
                continue;
            }
            relations.Add(AiKnowledgeRelation.Create(knowledgeId, documentId, sourceId, targetId,
                raw.RelationType, raw.Weight, raw.EvidenceChunkIds));
        }
        return relations;
    }

    private async Task InsertBatchAsync<T>(IReadOnlyList<T> rows, int batchSize, CancellationToken ct)
        where T : class
    {
        for (var offset = 0; offset < rows.Count; offset += batchSize)
        {
            var take = Math.Min(batchSize, rows.Count - offset);
            var slice = rows.Skip(offset).Take(take).ToList();
            // 显式指定实体类型：开放泛型下 Insert(object) 重载会抢走解析，导致 FreeSql 取不到表信息。
            await fsql.Insert<T>(slice).ExecuteAffrowsAsync(ct);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "知识编译状态行并发创建冲突，已转 CAS 判定：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void LogConcurrentCreateFailed(ILogger logger,
            Exception exception, long knowledgeId, long documentId);

        [LoggerMessage(Level = LogLevel.Information, Message = "知识编译完成写入被更高优先写者取代，已忽略：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void LogCompleteSuperseded(ILogger logger, long knowledgeId,
            long documentId);

        [LoggerMessage(Level = LogLevel.Information, Message = "知识编译失败写入被更高优先写者取代，已忽略：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void LogFailSuperseded(ILogger logger, long knowledgeId,
            long documentId);

        [LoggerMessage(Level = LogLevel.Information, Message = "知识编译跳过写入被更高优先写者取代，已忽略：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void LogSkipSuperseded(ILogger logger, long knowledgeId,
            long documentId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "知识编译阶段推进被更高优先写者取代，已忽略：knowledgeId={KnowledgeId}, documentId={DocumentId}, stage={Stage}")]
        public static partial void LogStageSuperseded(ILogger logger, long knowledgeId,
            long documentId, string stage);
    }
}
