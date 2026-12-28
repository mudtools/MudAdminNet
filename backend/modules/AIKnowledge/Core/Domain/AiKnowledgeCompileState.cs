using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 文档编译状态与 digest：独立于索引状态展示，乐观锁（Version）保证并发重编只有一个写者。
/// </summary>
public sealed class AiKnowledgeCompileState : ConcurrencyEntity
{
    /// <summary>digest 列宽；与 <c>ai_knowledge_compile_state.digest</c> 对齐。</summary>
    public const int MaxDigestLength = 64;

    /// <summary>阶段列宽；与 <c>stage</c> 对齐。</summary>
    public const int MaxStageLength = 16;

    /// <summary>错误码列宽；与 <c>error_code</c> 对齐。</summary>
    public const int MaxErrorCodeLength = 32;

    /// <summary>错误信息列宽；与 <c>error_message</c> 对齐。</summary>
    public const int MaxErrorMessageLength = 1_024;

    /// <summary>产物计数 JSON 列宽；与 <c>artifact_counts_json</c> 对齐。</summary>
    public const int MaxArtifactCountsLength = 512;

    /// <summary>编译阶段：结构树。</summary>
    public const string StageTree = "tree";

    /// <summary>编译阶段：页索引。</summary>
    public const string StagePageIndex = "page_index";

    /// <summary>编译阶段：Wiki 摘要。</summary>
    public const string StageWiki = "wiki";

    /// <summary>编译阶段：Claim 原子事实抽取。</summary>
    public const string StageClaims = "claims";

    /// <summary>编译阶段：图谱实体/关系抽取。</summary>
    public const string StageGraph = "graph";

    /// <summary>编译阶段：本体断言抽取。</summary>
    public const string StageOntology = "ontology";

    /// <summary>编译状态行主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>最近一次编译尝试的阶段。</summary>
    public string? Stage { get; set; }

    /// <summary>命中复用的编译输入 digest。</summary>
    public string? Digest { get; set; }

    /// <summary>编译状态（见 <see cref="AiKnowledgeCompileStatus"/>）。</summary>
    public string Status { get; set; } = AiKnowledgeCompileStatus.Pending;

    /// <summary>失败分类（闭合集合）。</summary>
    public string? ErrorCode { get; set; }

    /// <summary>失败原因（展示截断文本）。</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>产物计数 JSON。</summary>
    public string? ArtifactCountsJson { get; set; }

    /// <summary>编译开始时间（UTC）。</summary>
    public DateTime? StartedAtUtc { get; set; }

    /// <summary>编译结束时间（UTC）。</summary>
    public DateTime? FinishedAtUtc { get; set; }

    /// <summary>新建编译状态行。</summary>
    public static AiKnowledgeCompileState Create(long knowledgeId, long documentId)
        => new()
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            Status = AiKnowledgeCompileStatus.Pending,
            Version = 1
        };

    /// <summary>置为编译中并记录本次 digest。</summary>
    public void MarkCompiling(string? digest, DateTime startedAtUtc)
    {
        Status = AiKnowledgeCompileStatus.Compiling;
        Digest = Normalize(digest, MaxDigestLength);
        Stage = null;
        ErrorCode = null;
        ErrorMessage = null;
        ArtifactCountsJson = null;
        StartedAtUtc = startedAtUtc;
        FinishedAtUtc = null;
    }

    /// <summary>置为完成并写入产物计数。</summary>
    public void MarkReady(AiKnowledgeCompileArtifactCounts counts, DateTime finishedAtUtc)
    {
        Status = AiKnowledgeCompileStatus.Ready;
        Stage = null;
        ErrorCode = null;
        ErrorMessage = null;
        ArtifactCountsJson = SerializeCounts(counts);
        FinishedAtUtc = finishedAtUtc;
    }

    /// <summary>置为失败并记录分类与原因。</summary>
    public void MarkFailed(string errorCode, string? message, DateTime finishedAtUtc)
    {
        Status = AiKnowledgeCompileStatus.Failed;
        ErrorCode = Normalize(errorCode, MaxErrorCodeLength);
        ErrorMessage = Normalize(message, MaxErrorMessageLength);
        FinishedAtUtc = finishedAtUtc;
    }

    /// <summary>
    /// 置为跳过：降级原因同时写入错误码与展示文案，避免闭合集合里的跳过分类（如
    /// <see cref="AiKnowledgeCompileErrorCodes.CompileDisabled"/>）在状态行上丢失。
    /// </summary>
    public void MarkSkipped(string errorCode, string? reason)
    {
        Status = AiKnowledgeCompileStatus.Skipped;
        ErrorCode = Normalize(errorCode, MaxErrorCodeLength);
        ErrorMessage = Normalize(reason, MaxErrorMessageLength);
        FinishedAtUtc = null;
    }

    /// <summary>解析产物计数；空或非法返回零计数。</summary>
    public AiKnowledgeCompileArtifactCounts GetArtifactCounts()
    {
        if (string.IsNullOrWhiteSpace(ArtifactCountsJson))
        {
            return new AiKnowledgeCompileArtifactCounts(0, 0, 0);
        }

        try
        {
            var parsed = System.Text.Json.JsonSerializer.Deserialize<CountRow>(ArtifactCountsJson, JsonDefaults.Storage);
            return new AiKnowledgeCompileArtifactCounts(
                parsed?.StructureNodes ?? 0, parsed?.PageIndexRows ?? 0, parsed?.WikiEntries ?? 0,
                parsed?.GraphEntities ?? 0, parsed?.GraphRelations ?? 0, parsed?.OntologyAssertions ?? 0,
                parsed?.GraphSkipped ?? false, parsed?.OntologySkipped ?? false, parsed?.Claims ?? 0);
        }
        catch (System.Text.Json.JsonException)
        {
            return new AiKnowledgeCompileArtifactCounts(0, 0, 0);
        }
    }

    private static string? SerializeCounts(AiKnowledgeCompileArtifactCounts counts)
        => System.Text.Json.JsonSerializer.Serialize(new CountRow(counts.StructureNodes, counts.PageIndexRows,
            counts.WikiEntries, counts.GraphEntities, counts.GraphRelations, counts.OntologyAssertions,
            counts.GraphSkipped, counts.OntologySkipped, counts.Claims), JsonDefaults.Storage);

    private static string? Normalize(string? value, int maxLength)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim() is { Length: > 0 } trimmed
            ? trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength]
            : null;

    /// <summary>产物计数的私有序列化行；非持久化领域类型，不参与实体映射。</summary>
    [NonPersistentDomainType]
    private sealed record CountRow(
        int StructureNodes,
        int PageIndexRows,
        int WikiEntries,
        int GraphEntities = 0,
        int GraphRelations = 0,
        int OntologyAssertions = 0,
        bool GraphSkipped = false,
        bool OntologySkipped = false,
        int Claims = 0);
}
