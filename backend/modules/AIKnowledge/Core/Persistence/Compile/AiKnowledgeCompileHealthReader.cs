using System.Globalization;

using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// 编译健康读取：以就绪文档为主表左连编译状态，输出目标代次是否就绪与产物计数。
/// </summary>
public sealed class AiKnowledgeCompileHealthReader(IFreeSql fsql)
{
    public async Task<AiKnowledgeCompileHealthVo> LoadHealthAsync(long knowledgeId, long? documentId,
        bool compileEnabled, bool globalCompileEnabled, bool compileOverridden, CancellationToken ct = default)
    {
        var query = fsql.Select<AiKnowledgeDocument, AiKnowledgeCompileState>()
            .LeftJoin((document, state) => document.Id == state.DocumentId
                                            && document.KnowledgeId == state.KnowledgeId
                                            && state.DelFlag == "0")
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
            var targetReady = state is not null && state.IsTargetReady(row.Document.IndexGeneration);
            return new AiKnowledgeCompileStateVo(
                row.Document.Id.ToString(CultureInfo.InvariantCulture),
                row.Document.FileName,
                status,
                state?.ArtifactDigest,
                state?.Stage,
                state?.ErrorCode,
                state?.ErrorMessage,
                state?.GetArtifactCounts() ?? new AiKnowledgeCompileArtifactCounts(0, 0, 0),
                (state?.RequestedSeq ?? 0).ToString(CultureInfo.InvariantCulture),
                (state?.CompletedSeq ?? 0).ToString(CultureInfo.InvariantCulture),
                state?.TargetIndexGeneration ?? 0,
                state?.ArtifactIndexGeneration ?? 0,
                state?.HasArtifact ?? false,
                targetReady,
                state?.AttemptCount ?? 0,
                state?.NextRetryAtUtc,
                state?.LeaseUntil,
                state?.StartedAtUtc,
                state?.FinishedAtUtc);
        }).ToList();

        return new AiKnowledgeCompileHealthVo(
            knowledgeId.ToString(CultureInfo.InvariantCulture),
            compileEnabled,
            compileOverridden,
            globalCompileEnabled,
            details.Count,
            details.Count(item => item.TargetReady),
            details.Count(item => item.Status == AiKnowledgeCompileStatus.Failed),
            details.Count(item => item.Status is AiKnowledgeCompileStatus.Pending
                or AiKnowledgeCompileStatus.Compiling),
            details.Count(item => item.Status == AiKnowledgeCompileStatus.Pending),
            details.Count(item => item.Status == AiKnowledgeCompileStatus.Compiling),
            details.Count(item => item.Status == AiKnowledgeCompileStatus.Skipped),
            details);
    }
}
