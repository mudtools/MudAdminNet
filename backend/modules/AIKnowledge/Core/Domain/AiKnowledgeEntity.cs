using System.Text.Json;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 图谱实体行：一篇文档抽取出的实体，按 <c>(knowledge_id, document_id, normalized_name, type)</c> 去重。
/// 跨文档的同名同类型实体由读取层聚合并集（别名、描述取并/最长），物理行仍以文档为替换单元。
/// </summary>
public sealed class AiKnowledgeEntity : AuditableEntity
{
    /// <summary>名称列宽；与 <c>ai_knowledge_entity.name</c> 对齐。</summary>
    public const int MaxNameLength = 256;

    /// <summary>归一化名称列宽；与 <c>normalized_name</c> 对齐。</summary>
    public const int MaxNormalizedNameLength = 256;

    /// <summary>类型列宽；与 <c>type</c> 对齐。</summary>
    public const int MaxTypeLength = 64;

    /// <summary>描述列宽；与 <c>description</c> 对齐。</summary>
    public const int MaxDescriptionLength = 1_024;

    /// <summary>别名 JSON 列宽；与 <c>aliases_json</c> 对齐。</summary>
    public const int MaxAliasesLength = 2_000;

    /// <summary>实体主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>来源文档主键（产物替换单元）。</summary>
    public long DocumentId { get; set; }

    /// <summary>展示名（模型抽取原文，截断落库）。</summary>
    public string Name { get; set; } = "";

    /// <summary>归一化名称（小写、空白折叠），去重键的一部分。</summary>
    public string NormalizedName { get; set; } = "";

    /// <summary>实体类型（如 person / org / location），小写归一。</summary>
    public string Type { get; set; } = AiKnowledgeGraphNormalizer.UnknownType;

    /// <summary>别名清单 JSON（数组，已去重截断）；无别名为 <c>null</c>。</summary>
    public string? AliasesJson { get; set; }

    /// <summary>实体描述；缺失为 <c>null</c>。</summary>
    public string? Description { get; set; }

    /// <summary>新建实体行并做归一化与列宽规范化。</summary>
    public static AiKnowledgeEntity Create(long knowledgeId, long documentId, string name, string type,
        IReadOnlyList<string>? aliases = null, string? description = null)
    {
        var normalizedName = AiKnowledgeGraphNormalizer.NormalizeName(name);
        var normalizedType = AiKnowledgeGraphNormalizer.NormalizeType(type);
        if (normalizedName.Length == 0)
        {
            throw new DomainException("图谱实体名称不能为空");
        }

        var distinctAliases = (aliases ?? [])
            .Select(AiKnowledgeGraphNormalizer.NormalizeName)
            .Where(item => item.Length > 0 && !string.Equals(item, normalizedName, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Take(20)
            .ToArray();

        return new AiKnowledgeEntity
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            Name = AiKnowledgeGraphNormalizer.Truncate(name, MaxNameLength),
            NormalizedName = normalizedName.Length <= MaxNormalizedNameLength
                ? normalizedName
                : normalizedName[..MaxNormalizedNameLength],
            Type = normalizedType.Length <= MaxTypeLength ? normalizedType : normalizedType[..MaxTypeLength],
            AliasesJson = distinctAliases.Length == 0
                ? null
                : JsonSerializer.Serialize(distinctAliases, JsonDefaults.Storage),
            Description = string.IsNullOrWhiteSpace(description)
                ? null
                : AiKnowledgeGraphNormalizer.Truncate(description, MaxDescriptionLength)
        };
    }

    /// <summary>解析别名清单；空或非法返回空集合。</summary>
    public IReadOnlyList<string> GetAliases()
    {
        if (string.IsNullOrWhiteSpace(AliasesJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(AliasesJson, JsonDefaults.Storage) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
