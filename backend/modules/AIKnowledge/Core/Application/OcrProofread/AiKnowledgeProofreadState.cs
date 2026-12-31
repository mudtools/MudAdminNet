using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 校对状态口径：草稿与已发布载荷是否等同决定「草稿未发布」；生效态只在发布任务收口后成立。
/// 统一由载荷比对推导，禁止以「草稿页数量非空」替代。
/// </summary>
internal static class AiKnowledgeProofreadState
{
    /// <summary>草稿与已发布载荷不一致即存在未发布修改。</summary>
    public static bool HasUnpublishedDraft(AiKnowledgeOcrCorrection? correction)
        => correction is not null && !PayloadsEqual(correction);

    /// <summary>重算文档校对状态：不等同已发布载荷为 draft，等同且启用为 active，否则 none。</summary>
    public static string ResolveStatus(AiKnowledgeOcrCorrection correction)
    {
        if (!PayloadsEqual(correction))
        {
            return AiKnowledgeProofreadStatus.Draft;
        }
        var published = ProofreadJson.DecodePayload(correction.PublishedJson);
        return correction.IsActive && published.Count > 0
            ? AiKnowledgeProofreadStatus.Active
            : AiKnowledgeProofreadStatus.None;
    }

    private static bool PayloadsEqual(AiKnowledgeOcrCorrection correction)
        => string.Equals(
            ProofreadJson.ComputePayloadHash(ProofreadJson.DecodePayload(correction.DraftJson)),
            ProofreadJson.ComputePayloadHash(ProofreadJson.DecodePayload(correction.PublishedJson)),
            StringComparison.Ordinal);
}
