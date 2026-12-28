using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// LLM-as-judge 打分器：以被测策略的模型作为裁判（未单独配置裁判模型时口径一致），
/// 解析失败按 0 分收敛并保留原始摘要，不使整批失败。
/// </summary>
internal sealed class AiEvalJudge(IAiNodeModelInvoker judgeModel)
{
    /// <summary>评判系统指令：要求模型只输出 JSON，分数为 0~1 的数值。</summary>
    private const string JudgeSystemInstruction =
        "你是严格的评测裁判。对照期望输出评估实际回答的质量：语义一致、信息正确、满足期望得高分；"
        + "偏离、遗漏关键点或答非所问得低分。只输出 JSON：{\"score\":0.0~1.0,\"reason\":\"简短中文理由\"}。";

    /// <summary>
    /// 引用准确率追加指令：仅当策略声明关注引用时生效，要求裁判额外给出 citationAccuracy。
    /// </summary>
    private const string CitationJudgeInstruction =
        "若实际回答包含引用来源，请评估关键论断是否有引用支撑，并额外输出 citationAccuracy（0.0~1.0）。";

    /// <summary>评判请求的最大输出 token。</summary>
    private const int JudgeMaxOutputTokens = 768;

    private readonly IAiNodeModelInvoker _judgeModel = judgeModel
        ?? throw new ArgumentNullException(nameof(judgeModel));

    public async Task<AiEvalCaseScore> JudgeAsync(SysAiEvalSet set, SysAiEvalCase evalCase,
        AiEvalStrategy strategy, AiEvalExecutionResult executed, CancellationToken ct)
    {
        var expected = AiEvalJsonCodec.ParseExpected(evalCase.ExpectationJson);
        var systemInstruction = strategy.CitationFocused
            ? JudgeSystemInstruction + CitationJudgeInstruction
            : JudgeSystemInstruction;
        var request = new AiNodeModelRequest(
            new AiNodeCallContext(0, "eval", set.AgentId, set.AgentVersionId, null, "judge", AiNodeTypes.Llm,
                AiWorkflowRunSources.Automation),
            strategy.ModelKey,
            systemInstruction,
            [new AiNodeChatMessage("user", BuildJudgePrompt(expected, executed.Content!, strategy.CitationFocused))],
            Parameters: null,
            StructuredOutput: null,
            MaxOutputTokens: JudgeMaxOutputTokens);

        (double Score, string Reason, double? CitationAccuracy) judged;
        try
        {
            var result = await _judgeModel.InvokeAsync(request, ct).ConfigureAwait(false);
            judged = ParseJudgeResult(result.Content, strategy.CitationFocused);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            judged = (0, $"评判调用失败：{AiEvalJsonCodec.Truncate(ex.Message, 200)}", null);
        }

        return new AiEvalCaseScore(evalCase.Id, strategy.Label, strategy.ModelKey, judged.Score,
            judged.Score >= evalCase.Threshold, judged.Reason, executed.Status,
            executed.InputTokens, executed.OutputTokens,
            CitationAccuracy: strategy.CitationFocused ? judged.CitationAccuracy : null,
            ReplayMode: strategy.ReplayMode);
    }

    private static (double Score, string Reason, double? CitationAccuracy) ParseJudgeResult(string? content,
        bool citationFocused)
    {
        if (!string.IsNullOrWhiteSpace(content))
        {
            try
            {
                using var document = JsonDocument.Parse(content);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("score", out var scoreElement)
                    && scoreElement.TryGetDouble(out var score))
                {
                    var reason = document.RootElement.TryGetProperty("reason", out var reasonElement)
                        && reasonElement.ValueKind == JsonValueKind.String
                            ? reasonElement.GetString() ?? string.Empty
                            : string.Empty;
                    double? citationAccuracy = null;
                    if (citationFocused
                        && document.RootElement.TryGetProperty("citationAccuracy", out var citationElement)
                        && citationElement.ValueKind == JsonValueKind.Number
                        && citationElement.TryGetDouble(out var citation))
                    {
                        citationAccuracy = Math.Clamp(citation, 0, 1);
                    }
                    return (Math.Clamp(score, 0, 1),
                        AiEvalJsonCodec.Truncate(
                            string.IsNullOrWhiteSpace(reason) ? "裁判未给出理由" : reason, 500),
                        citationAccuracy);
                }
            }
            catch (JsonException)
            {
                // 落到正则兜底：模型常在 JSON 外裹解释性文字
            }

            if (AiEvalJsonCodec.MatchScore(content) is { } parsed)
            {
                return (parsed, AiEvalJsonCodec.Truncate(content, 500), null);
            }
        }

        return (0,
            $"评判输出无法解析为分数：{AiEvalJsonCodec.Truncate(content ?? string.Empty, 120)}", null);
    }

    private static string BuildJudgePrompt(string expected, string actual, bool citationFocused)
    {
        var expectation = string.IsNullOrWhiteSpace(expected) ? "（无显式期望，按回答本身质量评分）" : expected;
        var schema = citationFocused
            ? "score 为 0.0~1.0 的数字，reason 为简短中文理由"
              + "，若实际回答含引用来源则 citationAccuracy 为关键论断有引用支撑的比例（0.0~1.0）"
            : "score 为 0.0~1.0 的数字，reason 为简短中文理由";
        return "【期望输出】\n" + expectation + "\n\n【实际输出】\n" + actual
               + "\n\n请只输出 JSON：" + schema + "。";
    }
}
