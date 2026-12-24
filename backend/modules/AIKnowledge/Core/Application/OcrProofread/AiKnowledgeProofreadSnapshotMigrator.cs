using Microsoft.Extensions.Logging;

using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 重跑换代后的校对稿对齐：普通重跑应用人工合并产出新基线快照后，把校对稿的发布载荷、指纹与
/// 基线锚点同步到新快照，使后续校对增量发布仍基于最新机器基线，且 digest 口径与重跑一致。
/// </summary>
public sealed partial class AiKnowledgeProofreadSnapshotMigrator(
    IAiKnowledgeOcrCorrectionStore correctionStore,
    IAiKnowledgeOcrSnapshotStore snapshotStore,
    ILogger<AiKnowledgeProofreadSnapshotMigrator> logger)
{
    /// <summary>
    /// 迁移校对稿到新基线；无生效校对、无有效合并载荷或源文件已变化时跳过（保留原状由重跑入口语义处理）。
    /// </summary>
    public async Task MigrateAsync(AiKnowledgeDocument document, AiKnowledgeOcrSnapshot baseline,
        string? effectiveProofreadJson, string? effectiveProofreadHash, CancellationToken ct = default)
    {
        if (baseline is null
            || string.IsNullOrWhiteSpace(effectiveProofreadJson)
            || string.IsNullOrWhiteSpace(effectiveProofreadHash))
        {
            return;
        }
        var correction = await correctionStore.GetCorrectionAsync(document.Id, ct);
        if (correction is null || !correction.IsActive
            || string.IsNullOrWhiteSpace(correction.PublishedJson)
            || string.Equals(correction.SourceSha256, baseline.SourceSha256, StringComparison.Ordinal) == false)
        {
            return;
        }
        // 已经对齐（同代重试或重复完成命令）时幂等跳过，避免无意义版本递增。
        if (correction.SnapshotId == baseline.Id
            && string.Equals(correction.PublishedHash, effectiveProofreadHash, StringComparison.Ordinal))
        {
            return;
        }
        var oldSnapshot = await snapshotStore.GetSnapshotByIdAsync(correction.SnapshotId, ct)
            ?? throw new ServiceException("原基线快照已不可用，请放弃草稿后重新校对");
        var merged = ProofreadJson.DecodePayload(effectiveProofreadJson);
        if (merged.Count == 0)
        {
            return;
        }
        var newGroups = ProofreadJson.DecodeGroups(baseline.GroupsJson);
        // 未发布草稿可能含额外改动，按新基线单独对齐而不是用已发布载荷覆盖。
        correction.DraftJson = ProofreadJson.EncodePayload(ProofreadSnapshotMerger.MergePages(
            oldSnapshot.GroupsJson, newGroups, ProofreadJson.DecodePayload(correction.DraftJson)));
        correction.PublishedJson = ProofreadJson.EncodePayload(merged);
        correction.PublishedHash = effectiveProofreadHash;
        correction.SnapshotId = baseline.Id;
        correction.BaselineHash = baseline.BaselineHash;
        correction.SourceSha256 = baseline.SourceSha256;
        await correctionStore.SaveCorrectionAsync(correction, correction.Version, ct);
        Log.ProofreadMigrated(logger, document.Id, oldSnapshot.Id, baseline.Id);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "重跑后校对稿已对齐新基线：documentId={DocumentId} oldSnapshotId={OldSnapshotId} newSnapshotId={NewSnapshotId}")]
        public static partial void ProofreadMigrated(ILogger logger, long documentId, long oldSnapshotId,
            long newSnapshotId);
    }
}
