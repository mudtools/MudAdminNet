using System.Globalization;
using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 文档元数据过滤求值。
/// <para>
/// 输入是检索前已按知识库/权限收窄过的文档元数据集合，输出再收紧后的文档主键集合：
/// <b>只收窄、不放宽</b>。空条件或未声明键集合与条件无交集时视为未应用（<see cref="Applied"/> = false），
/// 调用方保持原检索范围；已应用且命中零文档时由调用方返回空结果，不伪造命中。
/// </para>
/// </summary>
public static class MetadataFilterEvaluator
{
    /// <summary>求值结果；<see cref="Applied"/> 为 false 时调用方忽略过滤。</summary>
    public sealed record Result(bool Applied, IReadOnlyList<long> DocumentIds);

    public static Result Evaluate(IReadOnlyList<AiKnowledgeDocumentMetaRow> rows, AiMetadataFilter? filter,
        IReadOnlyCollection<string>? allowedKeys = null)
    {
        if (filter is null || filter.Conditions.Count == 0)
        {
            return new Result(false, []);
        }
        var allowed = allowedKeys is { Count: > 0 }
            ? new HashSet<string>(allowedKeys, StringComparer.OrdinalIgnoreCase)
            : null;
        var conditions = filter.Conditions
            .Where(condition => !string.IsNullOrWhiteSpace(condition.Key))
            .Where(condition => allowed is null || allowed.Contains(condition.Key))
            .ToArray();
        if (conditions.Length == 0)
        {
            return new Result(false, []);
        }

        var logicOr = string.Equals(filter.Logic?.Trim(), "or", StringComparison.OrdinalIgnoreCase);
        var matched = new List<long>(rows.Count);
        foreach (var row in rows)
        {
            var values = ParseValues(row.MetaFieldsJson);
            var matches = logicOr
                ? conditions.Any(condition => MatchesCondition(values, condition))
                : conditions.All(condition => MatchesCondition(values, condition));
            if (matches)
            {
                matched.Add(row.DocumentId);
            }
        }
        return new Result(true, matched);
    }

    /// <summary>解析文档元数据 JSON 对象；缺失或非法内容按“所有键都没有值”处理。</summary>
    private static Dictionary<string, List<string>> ParseValues(string? json)
    {
        var values = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return values;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return values;
            }
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var list = new List<string>();
                switch (property.Value.ValueKind)
                {
                    case JsonValueKind.String:
                        AddNonEmpty(list, property.Value.GetString());
                        break;
                    case JsonValueKind.Number:
                        AddNonEmpty(list, property.Value.GetRawText());
                        break;
                    case JsonValueKind.True:
                    case JsonValueKind.False:
                        AddNonEmpty(list, property.Value.GetRawText());
                        break;
                    case JsonValueKind.Array:
                        foreach (var item in property.Value.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String)
                            {
                                AddNonEmpty(list, item.GetString());
                            }
                            else if (item.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                            {
                                AddNonEmpty(list, item.GetRawText());
                            }
                        }
                        break;
                }
                values[property.Name] = list;
            }
            return values;
        }
        catch (JsonException)
        {
            return new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void AddNonEmpty(List<string> values, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            values.Add(value.Trim());
        }
    }

    private static bool MatchesCondition(Dictionary<string, List<string>> values, AiMetadataFilterCondition condition)
    {
        var op = AiMetadataOperators.Normalize(condition.Op);
        if (op is null)
        {
            return false;
        }
        // 键缺失等价于空值集合（抽取失败的文档落空对象）：empty 命中，其余操作符一律不命中，只收窄不放宽。
        if (!values.TryGetValue(condition.Key, out var candidates))
        {
            return op == AiMetadataOperators.Empty;
        }
        var expected = condition.Value?.Trim() ?? string.Empty;
        return op switch
        {
            AiMetadataOperators.Empty => candidates.Count == 0,
            AiMetadataOperators.NotEmpty => candidates.Count > 0,
            AiMetadataOperators.Equal => candidates.Any(value => EqualsIgnoreCase(value, expected)),
            AiMetadataOperators.NotEqual => candidates.Count > 0
                                            && candidates.All(value => !EqualsIgnoreCase(value, expected)),
            AiMetadataOperators.Contains => candidates.Any(value => ContainsIgnoreCase(value, expected)),
            AiMetadataOperators.NotContains => candidates.Count > 0
                                               && candidates.All(value => !ContainsIgnoreCase(value, expected)),
            AiMetadataOperators.StartsWith => candidates.Any(value =>
                value.StartsWith(expected, StringComparison.OrdinalIgnoreCase)),
            AiMetadataOperators.EndsWith => candidates.Any(value =>
                value.EndsWith(expected, StringComparison.OrdinalIgnoreCase)),
            AiMetadataOperators.In => Split(expected).Any(item =>
                candidates.Any(value => EqualsIgnoreCase(value, item))),
            AiMetadataOperators.NotIn => candidates.Count > 0
                                         && candidates.All(value => !Split(expected).Any(item =>
                                             EqualsIgnoreCase(value, item))),
            AiMetadataOperators.GreaterThan => candidates.Any(value => Compare(value, expected, ">")),
            AiMetadataOperators.LessThan => candidates.Any(value => Compare(value, expected, "<")),
            AiMetadataOperators.GreaterOrEqual => candidates.Any(value => Compare(value, expected, ">=")),
            AiMetadataOperators.LessOrEqual => candidates.Any(value => Compare(value, expected, "<=")),
            _ => false,
        };
    }

    private static bool EqualsIgnoreCase(string left, string right)
        => string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool ContainsIgnoreCase(string value, string expected)
        => expected.Length == 0 || value.Contains(expected, StringComparison.OrdinalIgnoreCase);

    private static string[] Split(string value)
        => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>数值优先比较（避免 "10" &lt; "2"），无法解析时退回字典序。</summary>
    private static bool Compare(string left, string right, string op)
    {
        if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out var leftNumber)
            && double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var rightNumber))
        {
            return op switch
            {
                ">" => leftNumber > rightNumber,
                "<" => leftNumber < rightNumber,
                ">=" => leftNumber >= rightNumber,
                "<=" => leftNumber <= rightNumber,
                _ => false,
            };
        }
        var comparison = string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
        return op switch
        {
            ">" => comparison > 0,
            "<" => comparison < 0,
            ">=" => comparison >= 0,
            "<=" => comparison <= 0,
            _ => false,
        };
    }
}
