using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 评测 JSON 编解码单一入口：用例输入/期望解析、回放模式校验、裁判分数兜底提取与文本截断。
/// 统一原先散落在评测服务内的多份手写 JsonDocument 读取，避免解析口径漂移。
/// </summary>
internal static partial class AiEvalJsonCodec
{
    /// <summary>裁判输出的兜底分数提取（模型常在 JSON 外裹解释性文字）。</summary>
    private static readonly Regex ScorePattern = GetScorePattern();

    /// <summary>解析用例输入 JSON：query + variables + sourceRunId（脏数据按空输入收敛）。</summary>
    public static AiEvalCaseInput ParseInput(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var query = root.TryGetProperty("query", out var queryElement)
                && queryElement.ValueKind == JsonValueKind.String
                    ? queryElement.GetString() ?? string.Empty
                    : string.Empty;
            var variables = root.TryGetProperty("variables", out var variablesElement)
                && variablesElement.ValueKind == JsonValueKind.Object
                    ? variablesElement.Clone()
                    : JsonElementParse("{}");
            var sourceRunId = root.TryGetProperty("sourceRunId", out var runElement)
                && runElement.ValueKind == JsonValueKind.Number
                && runElement.TryGetInt64(out var runId)
                    ? (long?)runId
                    : null;
            return new AiEvalCaseInput(query, variables, sourceRunId);
        }
        catch (JsonException)
        {
            return new AiEvalCaseInput(string.Empty, JsonElementParse("{}"));
        }
    }

    /// <summary>解析期望输出 JSON：取 expected 字符串，缺失或脏数据按空串收敛。</summary>
    public static string ParseExpected(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("expected", out var expected)
                && expected.ValueKind == JsonValueKind.String
                    ? expected.GetString() ?? string.Empty
                    : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    /// <summary>校验策略回放模式仅支持 live / recorded。</summary>
    public static void ValidateReplayModes(IEnumerable<AiEvalStrategy> strategies)
    {
        foreach (var strategy in strategies)
        {
            if (!AiEvalReplayModes.IsValid(strategy.ReplayMode))
            {
                throw new ArgumentException(
                    $"评测策略 ReplayMode 非法（{strategy.ReplayMode ?? "null"}），仅支持 live / recorded",
                    nameof(strategies));
            }
        }
    }

    /// <summary>克隆一段原始 JSON 为可独立存活的 JsonElement。</summary>
    public static JsonElement JsonElementParse(string raw)
    {
        using var document = JsonDocument.Parse(raw);
        return document.RootElement.Clone();
    }

    public static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>从 JSON 外裹文字中兜底提取分数（已 clamp 到 0~1）；无匹配返回 null。</summary>
    public static double? MatchScore(string content)
    {
        var match = ScorePattern.Match(content);
        if (match.Success
            && double.TryParse(match.Value.Split(':').Last(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var parsed))
        {
            return Math.Clamp(parsed, 0, 1);
        }

        return null;
    }

    [GeneratedRegex("\"score\"\\s*:\\s*(?:0?\\.\\d+|1(?:\\.0+)?|0)", RegexOptions.CultureInvariant)]
    private static partial Regex GetScorePattern();
}
