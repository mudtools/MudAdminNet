using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 人工校对上下文来源：只返回「当前源文件未变且已发布」的可用校对基线，
/// 供普通重跑决定跳过预抽取短路并执行页内合并。
/// </summary>
public sealed class AiKnowledgeOcrProofreadSource(
    IAiKnowledgeOcrSnapshotStore snapshotStore,
    IAiKnowledgeOcrCorrectionStore correctionStore)
{
    /// <summary>加载生效校对上下文；不适用或源文件已变化时返回 <c>null</c>。</summary>
    public async Task<ApplicableProofread?> LoadApplicableAsync(long documentId, long sourceOssId,
        string contentSha256, CancellationToken ct = default)
    {
        var correction = await correctionStore.GetCorrectionAsync(documentId, ct);
        if (correction is not { IsActive: true }
            || string.IsNullOrWhiteSpace(correction.PublishedJson)
            || string.Equals(correction.PublishedJson, AiKnowledgeOcrCorrection.EmptyPayload,
                StringComparison.Ordinal))
        {
            return null;
        }

        var snapshot = await snapshotStore.GetSnapshotAsync(documentId, ct);
        if (snapshot is null
            || snapshot.SourceOssId != sourceOssId
            || !string.Equals(snapshot.SourceSha256, correction.SourceSha256, StringComparison.Ordinal)
            || !string.Equals(contentSha256, snapshot.SourceSha256, StringComparison.Ordinal))
        {
            return null;
        }

        return new ApplicableProofread(snapshot, correction);
    }

    /// <summary>文档是否已有 OCR 行级基线快照（PDF 复用短路的前置条件）。</summary>
    public async Task<bool> HasSnapshotAsync(long documentId, CancellationToken ct = default)
        => await snapshotStore.GetSnapshotAsync(documentId, ct) is not null;

    /// <summary>可参与分块合并的人工校对基线。</summary>
    public sealed record ApplicableProofread(AiKnowledgeOcrSnapshot Snapshot, AiKnowledgeOcrCorrection Correction);
}
