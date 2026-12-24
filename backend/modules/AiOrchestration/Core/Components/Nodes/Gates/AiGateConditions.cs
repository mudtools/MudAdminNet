using System.Globalization;
using System.Text.Json;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;

/// <summary>
/// 分支门条件的解析口径（Switch/Categorize/Scored）：编译器与处理器共用同一份语法判据，
/// 杜绝「编译期认一套、运行期认另一套」的口径分裂。三类门的边条件均为短语法，不是通用表达式。
/// </summary>
internal static class AiGateConditions
{
    /// <summary>分支门类型集合（含既有 Condition）：调度器与编译器按此集合套用分支语义。</summary>
    public static readonly IReadOnlyList<string> GateTypes =
    [
        Api.Contracts.Ai.AiNodeTypes.Condition,
        Api.Contracts.Ai.AiNodeTypes.Switch,
        Api.Contracts.Ai.AiNodeTypes.Categorize,
        Api.Contracts.Ai.AiNodeTypes.Scored
    ];

    /// <summary>是否为分支门类型。</summary>
    public static bool IsGate(string type) => GateTypes.Contains(type, StringComparer.Ordinal);

    /// <summary>Switch 条件 <c>eq &lt;json&gt;</c>：json 为字符串/数字/布尔标量。</summary>
    public static bool TryParseEquality(string? condition, out JsonElement value)
    {
        const string prefix = "eq ";
        value = default;
        if (string.IsNullOrEmpty(condition) || !condition.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var literal = condition[prefix.Length..].Trim();
        if (literal.Length == 0)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(literal);
            var root = document.RootElement.Clone();
            if (root.ValueKind is not (JsonValueKind.String or JsonValueKind.Number
                or JsonValueKind.True or JsonValueKind.False))
            {
                return false;
            }

            value = root;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Categorize 条件 <c>kw &lt;关键字&gt;</c>：关键字可为任意非空文本（含空格）。</summary>
    public static bool TryParseKeyword(string? condition, out string keyword)
    {
        const string prefix = "kw ";
        if (string.IsNullOrEmpty(condition) || !condition.StartsWith(prefix, StringComparison.Ordinal))
        {
            keyword = string.Empty;
            return false;
        }

        keyword = condition[prefix.Length..].Trim();
        return keyword.Length > 0;
    }

    /// <summary>Scored 条件 <c>band &lt;min&gt;..&lt;max&gt;</c>：左闭右开；max 可省略表示正无穷。</summary>
    public static bool TryParseBand(string? condition, out double min, out double? max)
    {
        const string prefix = "band ";
        min = 0;
        max = null;
        if (string.IsNullOrEmpty(condition) || !condition.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var range = condition[prefix.Length..].Trim();
        var separator = range.IndexOf("..", StringComparison.Ordinal);
        if (separator <= 0 || !double.TryParse(range[..separator], NumberStyles.Float,
                CultureInfo.InvariantCulture, out min))
        {
            return false;
        }

        var upper = range[(separator + 2)..].Trim();
        if (upper.Length == 0)
        {
            return true;
        }

        if (!double.TryParse(upper, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedMax)
            || min >= parsedMax)
        {
            return false;
        }

        max = parsedMax;
        return true;
    }
}
