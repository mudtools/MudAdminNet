using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 抽取后处理编排：先按视觉档补不可读页，再并入文本附件与媒体引用，
/// 维持原有阶段顺序与失败注记语义。
/// </summary>
public sealed class AiKnowledgeExtractionPostProcessor(
    AiVisionTranscriptionStage visionTranscription,
    IndexAttachmentProcessor attachmentProcessor)
{
    public async Task<IndexAttachmentProcessor.AttachmentProcessResult> ApplyAsync(AiKnowledgeIndexLease lease,
        AiKnowledgeDocument document, AiKnowledgeBase knowledge, ReadOnlyMemory<byte> content,
        DocumentTextResult extracted, AiRagOptions limits, DocumentExtractionLimits extractionLimits,
        CancellationToken ct)
    {
        var afterVision = await visionTranscription.ApplyAsync(lease, document, knowledge, content, extracted,
            limits, ct);
        return await attachmentProcessor.ProcessAsync(document, afterVision, extractionLimits, ct);
    }
}
