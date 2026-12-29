using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>
/// 校对增量发布的任务上下文：目标代次领先主文档一代，切换前必须校验任务仍为最新有效且源文件未变。
/// </summary>
/// <param name="DocumentId">文档主键。</param>
/// <param name="KnowledgeId">知识库主键。</param>
/// <param name="TaskId">本次校对发布任务主键。</param>
/// <param name="TaskRunId">任务本次运行标识，防止旧运行晚到覆盖新结果。</param>
/// <param name="ExpectedBaseTargetId">开始重分块时读到的已发布目标主键；为空表示不做基准校验。</param>
/// <param name="TargetGeneration">本次计划产出的新代次。</param>
/// <param name="SourceSha256">开始重分块时的源文件 SHA256。</param>
public sealed record AiKnowledgeProofreadPublishContext(
    long DocumentId,
    long KnowledgeId,
    long TaskId,
    string TaskRunId,
    long? ExpectedBaseTargetId,
    int TargetGeneration,
    string SourceSha256);

/// <summary>分段发布端口：本地向量分段替换与外部向量预写，均要求持有有效租约。</summary>
public interface IAiKnowledgeIndexPublicationStore
{
    Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, string runId, DateTime completedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? mediaMetaJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, AiKnowledgeOcrSnapshot? baseline = null,
        CancellationToken ct = default);

    Task<long> PrepareExternalAsync(AiKnowledgeIndexLease lease, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime preparedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? mediaMetaJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, AiKnowledgeOcrSnapshot? baseline = null,
        CancellationToken ct = default);

    /// <summary>内置向量校对发布：同事务替换分段并推进文档到新目标代次。</summary>
    Task ReplaceProofreadChunksAsync(AiKnowledgeProofreadPublishContext context,
        IReadOnlyList<AiKnowledgeChunk> chunks, AiVectorTargetSnapshot target, string runId,
        DateTime completedAtUtc, string indexDigest, string? degradedReasons = null,
        CancellationToken ct = default);

    /// <summary>外部向量校对预写：插入分段与发件箱行，等待向量同步任务切换目标。</summary>
    Task<long> PrepareExternalProofreadAsync(AiKnowledgeProofreadPublishContext context,
        IReadOnlyList<AiKnowledgeChunk> chunks, AiVectorTargetSnapshot target, DateTime preparedAtUtc,
        string indexDigest, string? degradedReasons = null, CancellationToken ct = default);
}
