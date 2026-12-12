using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 元数据过滤条件的静态校验（PRD F5.3）。
/// <para>
/// 预览/召回测试传入的 <see cref="AiMetadataFilter"/> 在求值前先过一遍校验：
/// 字段名必须属于所选知识库的库级 schema（多个库取并集），操作符必须能归一化为
/// <see cref="AiMetadataOperators"/> 之一，枚举字段的取值必须落在声明白名单内。
/// 任一条件不合法直接抛 <see cref="ServiceException"/>（400），不允许像求值器那样
/// 静默忽略非法条件——否则用户会看到"条件写了但没生效"的黑盒行为。
/// </para>
/// </summary>
public static class AiMetadataFilterValidator
{
    /// <summary>校验并抛出首个聚合错误；无错误返回。供检索入口（预览）在求值前调用。</summary>
    public static void ValidateOrThrow(AiMetadataFilter? filter, IReadOnlyCollection<string?> schemaJsons)
    {
        var problems = Validate(filter, schemaJsons);
        if (problems.Count > 0)
        {
            throw new ServiceException($"元数据过滤条件无效：{string.Join("；", problems)}");
        }
    }

    /// <summary>纯函数校验，返回全部问题（空集合表示合法）；便于单元测试逐项断言。</summary>
    public static IReadOnlyList<string> Validate(AiMetadataFilter? filter, IReadOnlyCollection<string?> schemaJsons)
    {
        if (filter is null || filter.Conditions.Count == 0)
        {
            return [];
        }

        var problems = new List<string>();
        var logic = filter.Logic?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(logic) && logic is not ("and" or "or"))
        {
            problems.Add($"过滤逻辑「{filter.Logic}」无效，只能为 and 或 or");
        }

        // 多库预览时按字段名取并集：只要任一所选库声明了该字段就允许使用。
        var fields = new Dictionary<string, AiMetadataField>(StringComparer.OrdinalIgnoreCase);
        var enums = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var json in schemaJsons)
        {
            foreach (var field in AiKnowledgeMetadataSchema.Parse(json))
            {
                fields.TryAdd(field.Key, field);
                if (field.Enum is { Count: > 0 })
                {
                    if (!enums.TryGetValue(field.Key, out var set))
                    {
                        set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        enums[field.Key] = set;
                    }
                    foreach (var item in field.Enum)
                    {
                        set.Add(item);
                    }
                }
            }
        }
        var declaredKeys = fields.Keys.Order(StringComparer.Ordinal).ToArray();

        foreach (var condition in filter.Conditions)
        {
            var key = condition.Key?.Trim() ?? string.Empty;
            if (key.Length == 0)
            {
                problems.Add("存在字段名为空的过滤条件");
                continue;
            }
            var op = AiMetadataOperators.Normalize(condition.Op);
            if (op is null)
            {
                problems.Add($"字段「{key}」的操作符「{condition.Op}」不受支持");
                continue;
            }
            if (!fields.ContainsKey(key))
            {
                problems.Add(declaredKeys.Length == 0
                    ? $"字段「{key}」不在所选知识库的元数据 schema 中（未声明任何字段）"
                    : $"字段「{key}」不在所选知识库的元数据 schema 中（已声明：{string.Join("、", declaredKeys)}）");
                continue;
            }

            var rawValue = condition.Value?.Trim() ?? string.Empty;
            if (op is AiMetadataOperators.In or AiMetadataOperators.NotIn)
            {
                if (rawValue.Length == 0)
                {
                    problems.Add($"字段「{key}」的 {op} 操作符必须提供逗号分隔的取值");
                    continue;
                }
                CheckEnum(problems, key, enums, SplitItems(rawValue));
            }
            else if (rawValue.Length > 0)
            {
                CheckEnum(problems, key, enums, [rawValue]);
            }
        }
        return problems;
    }

    private static void CheckEnum(List<string> problems, string key,
        Dictionary<string, HashSet<string>> enums, IReadOnlyList<string> values)
    {
        if (!enums.TryGetValue(key, out var allowed) || allowed.Count == 0)
        {
            return;
        }
        foreach (var value in values)
        {
            if (!allowed.Contains(value))
            {
                problems.Add($"字段「{key}」为枚举字段，取值「{value}」不在白名单内（可选：{string.Join("、", allowed.Order(StringComparer.Ordinal))})");
                return;
            }
        }
    }

    private static string[] SplitItems(string value)
        => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
