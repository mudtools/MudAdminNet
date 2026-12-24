using System.Text.Json;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 本体断言行：一篇文档抽取出的主语-谓语-宾语三元组，
/// 按 <c>(knowledge_id, document_id, subject, predicate, object_value)</c> 去重，
/// 用于结构化问答与强约束遍历。
/// </summary>
public sealed class AiKnowledgeOntologyAssertion : AuditableEntity
{
    /// <summary>主语列宽；与 <c>subject</c> 对齐。</summary>
    public const int MaxSubjectLength = 256;

    /// <summary>谓语列宽；与 <c>predicate</c> 对齐。</summary>
    public const int MaxPredicateLength = 128;

    /// <summary>宾语列宽；与 <c>object_value</c> 对齐。</summary>
    public const int MaxObjectLength = 256;

    /// <summary>证据分段 JSON 列宽；与 <c>evidence_chunk_ids_json</c> 对齐。</summary>
    public const int MaxEvidenceChunkIdsLength = 8_000;

    /// <summary>断言主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>来源文档主键（产物替换单元）。</summary>
    public long DocumentId { get; set; }

    /// <summary>主语。</summary>
    public string Subject { get; set; } = "";

    /// <summary>谓语（小写归一）。</summary>
    public string Predicate { get; set; } = "";

    /// <summary>宾语。</summary>
    public string ObjectValue { get; set; } = "";

    /// <summary>证据分段主键清单 JSON（数组，升序去重）；无证据为 <c>null</c>。</summary>
    public string? EvidenceChunkIdsJson { get; set; }

    /// <summary>新建断言行并做列宽规范化。</summary>
    public static AiKnowledgeOntologyAssertion Create(long knowledgeId, long documentId, string subject,
        string predicate, string objectValue, IReadOnlyList<long>? evidenceChunkIds = null)
    {
        var chunkIds = (evidenceChunkIds ?? []).Where(id => id > 0).Distinct().Order().ToArray();
        return new AiKnowledgeOntologyAssertion
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            Subject = AiKnowledgeGraphNormalizer.Truncate(subject, MaxSubjectLength),
            Predicate = AiKnowledgeGraphNormalizer.NormalizeName(predicate),
            ObjectValue = AiKnowledgeGraphNormalizer.Truncate(objectValue, MaxObjectLength),
            EvidenceChunkIdsJson = chunkIds.Length == 0
                ? null
                : JsonSerializer.Serialize(chunkIds, JsonDefaults.Storage)
        };
    }

    /// <summary>解析证据分段主键；空或非法返回空集合。</summary>
    public IReadOnlyList<long> GetEvidenceChunkIds()
    {
        if (string.IsNullOrWhiteSpace(EvidenceChunkIdsJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<long>>(EvidenceChunkIdsJson, JsonDefaults.Storage) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
