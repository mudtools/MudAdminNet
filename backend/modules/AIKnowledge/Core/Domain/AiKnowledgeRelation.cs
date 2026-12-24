using System.Text.Json;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 图谱关系行：一篇文档抽取出的实体间有向关系，
/// 按 <c>(knowledge_id, document_id, source_entity_id, target_entity_id, relation_type)</c> 去重。
/// </summary>
public sealed class AiKnowledgeRelation : AuditableEntity
{
    /// <summary>关系类型列宽；与 <c>relation_type</c> 对齐。</summary>
    public const int MaxRelationTypeLength = 64;

    /// <summary>证据分段 JSON 列宽；与 <c>evidence_chunk_ids_json</c> 对齐。</summary>
    public const int MaxEvidenceChunkIdsLength = 8_000;

    /// <summary>默认关系类型（模型未给出时落库）。</summary>
    public const string DefaultRelationType = "related_to";

    /// <summary>关系主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>来源文档主键（产物替换单元）。</summary>
    public long DocumentId { get; set; }

    /// <summary>源实体主键（同文档内的实体行）。</summary>
    public long SourceEntityId { get; set; }

    /// <summary>目标实体主键（同文档内的实体行）。</summary>
    public long TargetEntityId { get; set; }

    /// <summary>关系类型（小写归一）。</summary>
    public string RelationType { get; set; } = DefaultRelationType;

    /// <summary>关系权重（0–1，模型置信度）。</summary>
    public double Weight { get; set; }

    /// <summary>证据分段主键清单 JSON（数组，升序去重）；无证据为 <c>null</c>。</summary>
    public string? EvidenceChunkIdsJson { get; set; }

    /// <summary>新建关系行并规范化类型、权重与证据清单。</summary>
    public static AiKnowledgeRelation Create(long knowledgeId, long documentId, long sourceEntityId,
        long targetEntityId, string? relationType, double weight, IReadOnlyList<long>? evidenceChunkIds = null)
    {
        var chunkIds = (evidenceChunkIds ?? []).Where(id => id > 0).Distinct().Order().ToArray();
        return new AiKnowledgeRelation
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            SourceEntityId = sourceEntityId,
            TargetEntityId = targetEntityId,
            RelationType = AiKnowledgeGraphNormalizer.NormalizeRelationType(relationType),
            Weight = Math.Clamp(weight, 0d, 1d),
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
