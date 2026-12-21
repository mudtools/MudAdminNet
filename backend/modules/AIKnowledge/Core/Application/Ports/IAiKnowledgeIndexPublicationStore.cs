using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>分段发布端口：本地向量分段替换与外部向量预写，均要求持有有效租约。</summary>
public interface IAiKnowledgeIndexPublicationStore
{
    Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, string runId, DateTime completedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? mediaMetaJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, CancellationToken ct = default);

    Task<long> PrepareExternalAsync(AiKnowledgeIndexLease lease, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime preparedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? mediaMetaJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, CancellationToken ct = default);
}
