using System.Text.Json;

using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 结果削减中间件（源头为旧装饰器的 Clamp）：单条上限同时受本轮剩余字符预算约束；
/// 含技能注入边界的文本截断时保留完整结束边界，并返回合法 JSON 截断信封。
/// </summary>
internal sealed class ReductionMiddleware : IAiTurnMiddleware
{
    public int Order => 400;

    /// <inheritdoc />
    public async ValueTask<AiToolExecution> ToolInvokeAsync(AiTurnAttemptScope scope, AiToolInvocation invocation,
        AiToolInvokeNext next, CancellationToken ct)
    {
        var execution = await next(invocation, ct).ConfigureAwait(false);
        var limit = Math.Max(1, Math.Min(scope.ToolHardCap, scope.ToolBudget.RemainingChars));
        var clamped = Clamp(execution.Result, limit);
        return execution with { Result = clamped, Chars = AiToolErrorEnvelope.CharsOf(clamped) };
    }

    private static object? Clamp(object? result, int limit)
    {
        var text = AiToolErrorEnvelope.AsString(result);
        if (text is null || limit <= 0 || text.Length <= limit)
        {
            return result;
        }

        // 若结果含技能注入边界，截断时必须保留完整的结束边界，避免防注入隔离块被截断破坏
        string content;
        if (AiSkillToolBuilder.TryReadBoundaries(text, out var endMarker))
        {
            var suffixLength = endMarker.Length + 1; // "…" + 结束边界
            var headLength = Math.Clamp(limit - suffixLength, 0, text.Length);
            content = string.Concat(text.AsSpan(0, headLength), "…", endMarker);
        }
        else
        {
            content = text[..limit];
        }

        return AiToolErrorEnvelope.Serialize(new
        {
            error = "tool_result_truncated",
            message = $"工具返回内容超过单条上限（{limit} 字符），已截断；请缩小范围后重试",
            truncated = true,
            chars = text.Length,
            content
        });
    }
}
