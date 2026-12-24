namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 图谱名称归一化：实体去重键为 <c>(knowledge_id, document_id, normalized_name, type)</c>，
/// 归一化必须确定且幂等——同一实体的大小写、空白差异在抽取侧就合并，避免查询期再猜测。
/// </summary>
public static class AiKnowledgeGraphNormalizer
{
    /// <summary>未知/空实体类型的落库值。</summary>
    public const string UnknownType = "other";

    /// <summary>折叠首尾与内部空白并转小写；空输入返回空串。</summary>
    public static string NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        return string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Trim()
            .ToLowerInvariant();
    }

    /// <summary>类型同样折叠小写；空值回落到 <see cref="UnknownType"/>。</summary>
    public static string NormalizeType(string? value)
    {
        var normalized = NormalizeName(value);
        return normalized.Length == 0 ? UnknownType : normalized;
    }

    /// <summary>关系类型归一：大写蛇形（如 <c>works_for</c> / <c>LOCATED_IN</c>）统一为小写。</summary>
    public static string NormalizeRelationType(string? value)
    {
        var normalized = NormalizeName(value);
        return normalized.Length == 0 ? "related_to" : normalized;
    }

    /// <summary>按列宽截断；空白输入返回空串。</summary>
    public static string Truncate(string? value, int maxLength)
        => string.IsNullOrWhiteSpace(value) ? "" : value.Trim() is { Length: > 0 } trimmed
            ? trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength]
            : "";
}
